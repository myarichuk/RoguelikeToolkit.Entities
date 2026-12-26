using System.Collections;
using DefaultEcs;
using RoguelikeToolkit.Entities.Extensions;

namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// Reads the component values written by <see cref="SaveWriter"/>. Members are matched by name, so a save
    /// survives added, removed and widened members.
    /// </summary>
    internal sealed class SaveReader
    {
        // references to skipped objects and named types take extra levels, so allow more than the writer does
        private const int MaxDepth = SaveWriter.MaxDepth * 4;

        private readonly IReadOnlyList<Entity> _entities;
        private readonly IReadOnlyDictionary<string, Type> _allowedTypes;
        private readonly string[] _texts;
        private readonly string[][] _layouts;
        private readonly List<int> _entityStarts = new();
        private readonly Dictionary<int, object> _objects = new();
        private readonly Dictionary<object, object> _convertedObjects = new(ReferenceEqualityComparer<object>.Instance);
        private readonly HashSet<int> _skippedObjects = new();
        private readonly HashSet<(string Component, string Member)> _reportedMembers = new();
        private readonly List<string> _path = new();

        private string _componentName = string.Empty;
        private int _depth;

        /// <summary>
        /// Initializes a new instance of the <see cref="SaveReader"/> class and reads the tables.
        /// </summary>
        /// <param name="cursor">cursor over the save body</param>
        /// <param name="tablesPosition">position of the tables</param>
        /// <param name="entities">the entities that take the place of the saved ones, in order; may still be filled</param>
        /// <param name="allowedTypes">types that may stand in for a base type, by name</param>
        public SaveReader(SaveCursor cursor, int tablesPosition, IReadOnlyList<Entity> entities, IReadOnlyDictionary<string, Type> allowedTypes)
        {
            Cursor = cursor;
            _entities = entities;
            _allowedTypes = allowedTypes;

            var start = cursor.Position;
            cursor.Seek(tablesPosition);
            _texts = ReadStrings();
            _layouts = new string[cursor.ReadCount(4)][];
            for (var i = 0; i < _layouts.Length; i++)
            {
                _layouts[i] = ReadStrings();
            }

            cursor.Seek(start);
        }

        /// <summary>
        /// Gets the cursor.
        /// </summary>
        public SaveCursor Cursor { get; }

        /// <summary>
        /// Starts the next owner of values: the world first, then the entities in order.
        /// </summary>
        public void BeginEntity() => _entityStarts.Add(Cursor.Position);

        /// <summary>
        /// Reads a text stored in the text table.
        /// </summary>
        /// <returns>the text</returns>
        public string ReadSharedText() => At(_texts, Cursor.ReadInt32());

        /// <summary>
        /// Reads the number of an entity.
        /// </summary>
        /// <returns>the entity, or <c>default</c> for none</returns>
        public Entity ReadEntity()
        {
            var number = Cursor.ReadInt32();
            return number == 0 ? default : At(_entities, number - 1);
        }

        /// <summary>
        /// Skips a component.
        /// </summary>
        public void SkipComponent()
        {
            _depth = 0;
            Skip();
        }

        /// <summary>
        /// Reads one component value.
        /// </summary>
        /// <param name="name">component name, for messages</param>
        /// <param name="type">type to read the saved members into</param>
        /// <param name="convert">makes the component from what was read, or null if that is the component</param>
        /// <returns>the component</returns>
        /// <exception cref="InvalidDataException">the saved value does not fit the component type</exception>
        public object? ReadComponent(string name, Type type, Func<object, object?>? convert)
        {
            _componentName = name;
            _path.Clear();
            _depth = 0;
            try
            {
                var saved = Read(type);
                if (convert == null || saved == null)
                {
                    return saved;
                }

                // entities that shared the old object share the new one
                if (!_convertedObjects.TryGetValue(saved, out var component))
                {
                    component = convert(saved) ?? throw new InvalidOperationException("the upgrade returned null");
                    _convertedObjects.Add(saved, component);
                }

                return component;
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // the path still holds the way to the value that failed
                var where = _path.Count == 0 ? string.Empty : $", member '{string.Join(".", _path.Take(16))}'";
                throw new InvalidDataException($"Cannot load component '{name}'{where}: {e.Message}", e);
            }
        }

        private static T At<T>(IReadOnlyList<T> items, int index) =>
            index >= 0 && index < items.Count
                ? items[index]
                : throw new InvalidDataException("The entity save is damaged: it refers to something it does not contain.");

        private static InvalidDataException Mismatch(SavedValueKind kind, Type type) =>
            new($"the save holds a value of kind {kind}, which does not fit '{type}'");

        private string[] ReadStrings()
        {
            var result = new string[Cursor.ReadCount(4)];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = Cursor.ReadString();
            }

            return result;
        }

        private void Enter()
        {
            if (++_depth > MaxDepth)
            {
                throw new InvalidDataException("The entity save is damaged: values are nested too deep.");
            }
        }

        private object? Read(Type declaredType)
        {
            Enter();
            var position = Cursor.Position;
            var type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;
            var kind = (SavedValueKind)Cursor.ReadByte();
            object? value;

            if (kind == SavedValueKind.Null)
            {
                value = !declaredType.IsValueType || type != declaredType ? null : throw Mismatch(kind, type);
            }
            else if (kind == SavedValueKind.Reference)
            {
                value = ReadReference(type);
            }
            else if (kind == SavedValueKind.NamedType)
            {
                var name = ReadSharedText();
                if (!_allowedTypes.TryGetValue(name, out var namedType))
                {
                    throw new InvalidDataException(
                        $"the save holds a value of the type named '{name}'; allow it with {nameof(EntityPersistence)}.{nameof(EntityPersistence.AllowType)}");
                }

                value = type.IsAssignableFrom(namedType)
                    ? ReadExact((SavedValueKind)Cursor.ReadByte(), namedType, position)
                    : throw new InvalidDataException($"the save holds a '{namedType}', which does not fit '{type}'");
            }
            else
            {
                value = ReadExact(kind, type, position);
            }

            _depth--;
            return value;
        }

        private object ReadReference(Type type)
        {
            var target = At(_entityStarts, Cursor.ReadInt32()) + Cursor.ReadInt32();
            if (!_objects.TryGetValue(target, out var value))
            {
                // the object was first saved under a member or component that has been skipped, so read it now
                if (!_skippedObjects.Contains(target))
                {
                    throw new InvalidDataException("the save refers to an object it does not contain");
                }

                var next = Cursor.Position;
                Cursor.Seek(target);
                value = Read(type)!;
                Cursor.Seek(next);
            }

            if (!type.IsInstanceOfType(value) && _convertedObjects.TryGetValue(value, out var converted))
            {
                value = converted;
            }

            return type.IsInstanceOfType(value)
                ? value
                : throw new InvalidDataException($"the save refers to a '{value.GetType()}', which does not fit '{type}'");
        }

        private object ReadExact(SavedValueKind kind, Type type, int position)
        {
            object result;
            switch (kind)
            {
                case SavedValueKind.Object:
                    return ReadObject(type, position);
                case SavedValueKind.Array:
                case SavedValueKind.List:
                case SavedValueKind.Set:
                case SavedValueKind.Map:
                    return ReadCollection(kind, type, position);
                case SavedValueKind.Entity:
                    result = ReadEntity();
                    return type.IsInstanceOfType(result) ? result : throw Mismatch(kind, type);
                default:
                    result = SavedText.Convert(ReadScalar(kind), type);
                    if (!type.IsValueType && type != typeof(string))
                    {
                        _objects[position] = result;
                    }

                    return result;
            }
        }

        private object ReadScalar(SavedValueKind kind) => kind switch
        {
            SavedValueKind.Boolean => Cursor.ReadByte() != 0,
            SavedValueKind.SByte => (sbyte)Cursor.ReadByte(),
            SavedValueKind.Byte => Cursor.ReadByte(),
            SavedValueKind.Int16 => (short)Cursor.ReadUInt16(),
            SavedValueKind.UInt16 => Cursor.ReadUInt16(),
            SavedValueKind.Int32 => Cursor.ReadInt32(),
            SavedValueKind.UInt32 => (uint)Cursor.ReadInt32(),
            SavedValueKind.Int64 => Cursor.ReadInt64(),
            SavedValueKind.UInt64 => (ulong)Cursor.ReadInt64(),
            SavedValueKind.Single => BitConverter.Int32BitsToSingle(Cursor.ReadInt32()),
            SavedValueKind.Double => BitConverter.Int64BitsToDouble(Cursor.ReadInt64()),
            SavedValueKind.Decimal => new decimal(new[] { Cursor.ReadInt32(), Cursor.ReadInt32(), Cursor.ReadInt32(), Cursor.ReadInt32() }),
            SavedValueKind.Char => (char)Cursor.ReadUInt16(),
            SavedValueKind.String => Cursor.ReadString(),
            SavedValueKind.SharedText => ReadSharedText(),
            _ => throw new InvalidDataException($"The entity save is damaged: unknown value kind {(byte)kind}."),
        };

        private object ReadObject(Type type, int position)
        {
            var saved = At(_layouts, Cursor.ReadUInt16());
            var layout = TypeLayout.For(type);
            if (type.IsAbstract || type.IsPrimitive || type == typeof(object) || type == typeof(string) || type == typeof(Entity) ||
                layout.Collection != SavedValueKind.Null || layout.Unsupported != null)
            {
                throw Mismatch(SavedValueKind.Object, type);
            }

            var result = layout.CreateObject();
            if (!type.IsValueType)
            {
                // before the members, which may refer back to it
                _objects[position] = result;
            }

            // both sides are sorted by name
            var next = 0;
            foreach (var name in saved)
            {
                while (next < layout.Fields.Length && string.CompareOrdinal(layout.Fields[next].Key, name) < 0)
                {
                    next++;
                }

                _path.Add(name);
                if (next < layout.Fields.Length && layout.Fields[next].Key == name)
                {
                    var field = layout.Fields[next].Value;
                    field.SetValue(result, Read(field.FieldType));
                }
                else
                {
                    ReportDroppedMember(string.Join(".", _path));
                    Skip();
                }

                _path.RemoveAt(_path.Count - 1);
            }

            return result;
        }

        private object ReadCollection(SavedValueKind kind, Type type, int position)
        {
            var layout = TypeLayout.For(type);
            if (layout.Collection == SavedValueKind.Null)
            {
                layout = TypeLayout.For(TypeLayout.DefaultCollection(kind, type) ?? throw Mismatch(kind, type));
            }

            if ((layout.Collection == SavedValueKind.Map) != (kind == SavedValueKind.Map))
            {
                throw Mismatch(kind, type);
            }

            var comparer = kind is SavedValueKind.Set or SavedValueKind.Map ? (SavedComparer)Cursor.ReadByte() : SavedComparer.Default;
            var count = Cursor.ReadCount(kind == SavedValueKind.Map ? 2 : 1);
            var result = layout.CreateCollection(comparer, count);
            _objects[position] = result;
            _path.Add("[]");

            for (var i = 0; i < count; i++)
            {
                var item = Read(layout.ElementType);
                if (result is IDictionary map)
                {
                    map.Add(item ?? throw new InvalidDataException("a dictionary key is null"), Read(layout.ValueType));
                }
                else
                {
                    layout.AddItem(result, i, item);
                }
            }

            _path.RemoveAt(_path.Count - 1);
            return result;
        }

        private void Skip()
        {
            Enter();
            _skippedObjects.Add(Cursor.Position);
            var kind = (SavedValueKind)Cursor.ReadByte();
            if (kind == SavedValueKind.NamedType)
            {
                Cursor.Skip(4);
                kind = (SavedValueKind)Cursor.ReadByte();
            }

            switch (kind)
            {
                case SavedValueKind.Null:
                    break;
                case SavedValueKind.Entity:
                    Cursor.Skip(4);
                    break;
                case SavedValueKind.Reference:
                    Cursor.Skip(8);
                    break;
                case SavedValueKind.Object:
                    SkipMany(At(_layouts, Cursor.ReadUInt16()).Length);
                    break;
                case SavedValueKind.Array:
                case SavedValueKind.List:
                    SkipMany(Cursor.ReadCount(1));
                    break;
                case SavedValueKind.Set:
                    Cursor.Skip(1);
                    SkipMany(Cursor.ReadCount(1));
                    break;
                case SavedValueKind.Map:
                    Cursor.Skip(1);
                    SkipMany(Cursor.ReadCount(2) * 2);
                    break;
                default:
                    ReadScalar(kind);
                    break;
            }

            _depth--;
        }

        private void SkipMany(int count)
        {
            for (var i = 0; i < count; i++)
            {
                Skip();
            }
        }

        private void ReportDroppedMember(string member)
        {
            if (_reportedMembers.Add((_componentName, member)))
            {
                EntityDiagnostics.Warn(
                    $"The entity save has a value for '{member}' of component '{_componentName}', but there is no such member any more. The value is dropped.");
            }
        }
    }
}
