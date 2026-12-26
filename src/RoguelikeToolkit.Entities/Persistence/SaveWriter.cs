using System.Collections;
using DefaultEcs;
using RoguelikeToolkit.Entities.Extensions;

namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// Writes component values of one save into a <see cref="SaveBuffer"/>, and the tables they refer to.
    /// </summary>
    internal sealed class SaveWriter
    {
        /// <summary>Deepest nesting of values. Deeper data is a long chain of objects, which recursion cannot save.</summary>
        internal const int MaxDepth = 128;

        private readonly World _world;
        private readonly IReadOnlyDictionary<Entity, int> _entityNumbers;
        private readonly IReadOnlyDictionary<Type, string> _allowedTypes;
        private readonly Dictionary<object, (int Entity, int Offset)> _savedObjects = new(ReferenceEqualityComparer<object>.Instance);
        private readonly Dictionary<string, int> _textNumbers = new(StringComparer.Ordinal);
        private readonly List<string> _texts = new();
        private readonly Dictionary<TypeLayout, int> _layoutNumbers = new();
        private readonly List<TypeLayout> _layouts = new();
        private readonly List<string> _path = new();

        private int _entityNumber;
        private int _entityStart;
        private int _depth;

        /// <summary>
        /// Initializes a new instance of the <see cref="SaveWriter"/> class.
        /// </summary>
        /// <param name="world">world being saved</param>
        /// <param name="entityNumbers">numbers of the world's entities, from 1</param>
        /// <param name="allowedTypes">names of the types that may stand in for a base type</param>
        public SaveWriter(World world, IReadOnlyDictionary<Entity, int> entityNumbers, IReadOnlyDictionary<Type, string> allowedTypes)
        {
            _world = world;
            _entityNumbers = entityNumbers;
            _allowedTypes = allowedTypes;
        }

        /// <summary>
        /// Gets the bytes written so far.
        /// </summary>
        public SaveBuffer Buffer { get; } = new();

        /// <summary>
        /// Starts the next owner of values.
        /// </summary>
        /// <param name="number">entity number, 0 for the world</param>
        public void BeginEntity(int number)
        {
            _entityNumber = number;
            _entityStart = Buffer.Length;
        }

        /// <summary>
        /// Writes the number of a text that is likely to repeat.
        /// </summary>
        /// <param name="text">the text</param>
        public void WriteSharedText(string text)
        {
            if (!_textNumbers.TryGetValue(text, out var number))
            {
                number = _texts.Count;
                _textNumbers.Add(text, number);
                _texts.Add(text);
            }

            Buffer.WriteInt32(number);
        }

        /// <summary>
        /// Writes the number of an entity.
        /// </summary>
        /// <param name="entity">entity of the saved world; a disposed one is written as "none"</param>
        public void WriteEntityNumber(Entity entity)
        {
            if (!entity.IsAlive)
            {
                Buffer.WriteInt32(0);
                return;
            }

            Buffer.WriteInt32(_entityNumbers.TryGetValue(entity, out var number)
                ? number
                : throw new NotSupportedException(entity.World == _world
                    ? $"it refers to {entity}, which was created during the save"
                    : $"it refers to {entity} of another world"));
        }

        /// <summary>
        /// Writes one component value.
        /// </summary>
        /// <param name="name">component name, for messages</param>
        /// <param name="value">the component</param>
        /// <param name="type">component type</param>
        /// <exception cref="NotSupportedException">the component holds something that cannot be saved</exception>
        public void WriteComponent(string name, object? value, Type type)
        {
            _path.Clear();
            _depth = 0;
            try
            {
                Write(value, type);
            }
            catch (Exception e) when (e is not OutOfMemoryException and not OverflowException)
            {
                // the path still holds the way to the value that failed
                var where = _path.Count == 0 ? string.Empty : $", member '{string.Join(".", _path)}'";
                var owner = _entityNumber == 0 ? "of the world" : $"of {_entityNumbers.First(pair => pair.Value == _entityNumber).Key}";
                throw new NotSupportedException($"Cannot save component '{name}' {owner}{where}: {e.Message}.", e);
            }
        }

        /// <summary>
        /// Writes the texts and member names the values refer to.
        /// </summary>
        public void WriteTables()
        {
            Buffer.WriteInt32(_texts.Count);
            foreach (var text in _texts)
            {
                Buffer.WriteString(text);
            }

            Buffer.WriteInt32(_layouts.Count);
            foreach (var layout in _layouts)
            {
                Buffer.WriteInt32(layout.Fields.Length);
                foreach (var field in layout.Fields)
                {
                    Buffer.WriteString(field.Key);
                }
            }
        }

        private static bool CanReadBackAs(Type type, Type declaredType)
        {
            if (type == declaredType || type == Nullable.GetUnderlyingType(declaredType))
            {
                return true;
            }

            if (declaredType == typeof(object) &&
                (type.IsPrimitive || type == typeof(string) || type == typeof(decimal) || type == typeof(Entity)))
            {
                return true;
            }

            var collection = TypeLayout.For(type).Collection;
            return collection != SavedValueKind.Null && TypeLayout.DefaultCollection(collection, declaredType) == type;
        }

        private void Write(object? value, Type declaredType)
        {
            if (value == null)
            {
                WriteKind(SavedValueKind.Null);
                return;
            }

            if (++_depth > MaxDepth)
            {
                _path.RemoveRange(8, _path.Count - 8);
                throw new NotSupportedException($"objects are nested deeper than {MaxDepth} levels");
            }

            var type = value.GetType();
            var position = Buffer.Length;
            var isReference = !type.IsValueType && type != typeof(string);
            if (isReference && _savedObjects.TryGetValue(value, out var saved))
            {
                WriteKind(SavedValueKind.Reference);
                Buffer.WriteInt32(saved.Entity);
                Buffer.WriteInt32(saved.Offset);
            }
            else
            {
                if (isReference)
                {
                    _savedObjects.Add(value, (_entityNumber, position - _entityStart));
                }

                if (!CanReadBackAs(type, declaredType))
                {
                    WriteKind(SavedValueKind.NamedType);
                    WriteSharedText(_allowedTypes.TryGetValue(type, out var name)
                        ? name
                        : throw new NotSupportedException(
                            $"the member is declared as '{declaredType}' but holds a '{type}'; allow that type with {nameof(EntityPersistence)}.{nameof(EntityPersistence.AllowType)}"));
                }

                WriteExact(value, type);
            }

            _depth--;
        }

        private void WriteExact(object value, Type type)
        {
            if (TryWriteScalar(value))
            {
                return;
            }

            if (value is Entity entity)
            {
                WriteKind(SavedValueKind.Entity);
                WriteEntityNumber(entity);
                return;
            }

            if (SavedText.TryFormat(value, type, out var isShared) is { } text)
            {
                WriteKind(isShared ? SavedValueKind.SharedText : SavedValueKind.String);
                if (isShared)
                {
                    WriteSharedText(text);
                }
                else
                {
                    Buffer.WriteString(text);
                }

                return;
            }

            var layout = TypeLayout.For(type);
            if (layout.Unsupported != null)
            {
                throw new NotSupportedException(layout.Unsupported);
            }

            if (layout.Collection == SavedValueKind.Null)
            {
                WriteObject(value, layout);
            }
            else
            {
                WriteCollection((IEnumerable)value, layout);
            }
        }

        private bool TryWriteScalar(object value)
        {
            switch (value)
            {
                case bool v:
                    WriteKind(SavedValueKind.Boolean);
                    Buffer.WriteByte(v ? (byte)1 : (byte)0);
                    return true;
                case sbyte v:
                    WriteKind(SavedValueKind.SByte);
                    Buffer.WriteByte((byte)v);
                    return true;
                case byte v:
                    WriteKind(SavedValueKind.Byte);
                    Buffer.WriteByte(v);
                    return true;
                case short v:
                    WriteKind(SavedValueKind.Int16);
                    Buffer.WriteUInt16((ushort)v);
                    return true;
                case ushort v:
                    WriteKind(SavedValueKind.UInt16);
                    Buffer.WriteUInt16(v);
                    return true;
                case int v:
                    WriteKind(SavedValueKind.Int32);
                    Buffer.WriteInt32(v);
                    return true;
                case uint v:
                    WriteKind(SavedValueKind.UInt32);
                    Buffer.WriteInt32((int)v);
                    return true;
                case long v:
                    WriteKind(SavedValueKind.Int64);
                    Buffer.WriteInt64(v);
                    return true;
                case ulong v:
                    WriteKind(SavedValueKind.UInt64);
                    Buffer.WriteInt64((long)v);
                    return true;
                case float v:
                    WriteKind(SavedValueKind.Single);
                    Buffer.WriteInt32(BitConverter.SingleToInt32Bits(v));
                    return true;
                case double v:
                    WriteKind(SavedValueKind.Double);
                    Buffer.WriteInt64(BitConverter.DoubleToInt64Bits(v));
                    return true;
                case decimal v:
                    WriteKind(SavedValueKind.Decimal);
                    foreach (var part in decimal.GetBits(v))
                    {
                        Buffer.WriteInt32(part);
                    }

                    return true;
                case char v:
                    WriteKind(SavedValueKind.Char);
                    Buffer.WriteUInt16(v);
                    return true;
                case string v:
                    WriteKind(SavedValueKind.String);
                    Buffer.WriteString(v);
                    return true;
                default:
                    return false;
            }
        }

        private void WriteObject(object value, TypeLayout layout)
        {
            if (!_layoutNumbers.TryGetValue(layout, out var number))
            {
                number = _layouts.Count;
                _layoutNumbers.Add(layout, number);
                _layouts.Add(layout);
            }

            WriteKind(SavedValueKind.Object);
            Buffer.WriteUInt16(checked((ushort)number));
            foreach (var field in layout.Fields)
            {
                _path.Add(field.Key);
                Write(field.Value.GetValue(value), field.Value.FieldType);
                _path.RemoveAt(_path.Count - 1);
            }
        }

        private void WriteCollection(IEnumerable collection, TypeLayout layout)
        {
            WriteKind(layout.Collection);
            if (layout.Collection is SavedValueKind.Set or SavedValueKind.Map)
            {
                Buffer.WriteByte((byte)layout.GetComparer(collection));
            }

            var countPosition = Buffer.Length;
            var count = 0;
            Buffer.WriteInt32(0);
            _path.Add("[]");

            if (collection is IDictionary map)
            {
                foreach (DictionaryEntry entry in map)
                {
                    Write(entry.Key, layout.ElementType);
                    Write(entry.Value, layout.ValueType);
                    count++;
                }
            }
            else
            {
                foreach (var item in collection)
                {
                    Write(item, layout.ElementType);
                    count++;
                }
            }

            _path.RemoveAt(_path.Count - 1);
            Buffer.PatchInt32(countPosition, count);
        }

        private void WriteKind(SavedValueKind kind) => Buffer.WriteByte((byte)kind);
    }
}
