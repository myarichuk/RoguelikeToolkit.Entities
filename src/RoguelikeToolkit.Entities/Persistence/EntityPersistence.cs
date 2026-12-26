using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using DefaultEcs;
using RoguelikeToolkit.Entities.Components;
using RoguelikeToolkit.Entities.Extensions;
using RoguelikeToolkit.Entities.Factory;

namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// Saves all entities of a <see cref="World"/> to a stream and loads them back: component values, tags,
    /// parent links, references between entities, enabled state and global components.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The save holds the complete values, not template names, so changing a template later does not change creatures
    /// that already exist, and loading needs neither the templates nor an <see cref="EntityFactory"/>.
    /// </para>
    /// <para>
    /// Components are found by component name and members by member name. Members added since the save keep the value
    /// of a new object, removed ones are dropped with a warning through <see cref="EntityDiagnostics"/>, numbers widen.
    /// Mark members that should not be saved with <c>[field: NonSerialized]</c>.
    /// </para>
    /// <para>
    /// Both methods read or write the stream from its current position, need no seeking, and leave it open. The same
    /// state always gives the same bytes. Not thread-safe: nothing may change the world meanwhile.
    /// </para>
    /// </remarks>
    public sealed class EntityPersistence
    {
        /// <summary>
        /// Version of the save format this library writes. <see cref="Load"/> reads this version and every older one.
        /// </summary>
        /// <remarks>
        /// It covers how values are stored, not what the game's components mean. For changes in the game's own
        /// components, keep a version of the whole save and see <see cref="Upgrade{TSaved, T}"/>.
        /// </remarks>
        public const int FormatVersion = 1;

        private const int Magic = 0x45_54_4C_52; // "RLTE" in little-endian
        private const int HeaderSize = 16;
        private const int MinimumEntitySize = 13;
        private const int MinimumComponentSize = 5;

        private readonly World _world;
        private readonly ComponentTypeRegistry _registry = new();
        private readonly HashSet<Type> _ignoredTypes = new();
        private readonly HashSet<string> _ignoredNames = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, SavedComponent> _savedComponents = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Type, string> _allowedNames = new();
        private readonly Dictionary<string, Type> _allowedTypes = new(StringComparer.Ordinal);

        /// <summary>
        /// Initializes a new instance of the <see cref="EntityPersistence"/> class.
        /// </summary>
        /// <param name="world">world to save and to load into</param>
        /// <exception cref="ArgumentNullException"><paramref name="world"/> is null</exception>
        public EntityPersistence(World world) => _world = world ?? throw new ArgumentNullException(nameof(world));

        /// <summary>
        /// Leaves components of type <typeparamref name="T"/> out of saves, such as sprites or caches the game can
        /// rebuild. Loading skips them too.
        /// </summary>
        /// <typeparam name="T">component type</typeparam>
        /// <returns>this instance</returns>
        public EntityPersistence Ignore<T>()
        {
            _ignoredTypes.Add(typeof(T));
            if (_registry.TryGetComponentName(typeof(T), out var name))
            {
                _ignoredNames.Add(name);
            }

            return this;
        }

        /// <summary>
        /// Skips components by name when loading, for old saves with a component type that no longer exists.
        /// </summary>
        /// <param name="componentName">component name as used in templates</param>
        /// <returns>this instance</returns>
        /// <exception cref="ArgumentNullException"><paramref name="componentName"/> is null</exception>
        public EntityPersistence Ignore(string componentName)
        {
            _ignoredNames.Add(componentName ?? throw new ArgumentNullException(nameof(componentName)));
            return this;
        }

        /// <summary>
        /// Loads components saved as <paramref name="savedName"/> into <typeparamref name="T"/>, for a component that was renamed.
        /// </summary>
        /// <typeparam name="T">component type that has taken over</typeparam>
        /// <param name="savedName">component name in old saves</param>
        /// <returns>this instance</returns>
        /// <exception cref="ArgumentException"><paramref name="savedName"/> is empty or already has a type or an upgrade</exception>
        public EntityPersistence Rename<T>(string savedName) =>
            AddSavedComponent(savedName, new SavedComponent(typeof(T), typeof(T), null));

        /// <summary>
        /// Converts components saved as <paramref name="savedName"/> while loading, for a component whose members changed
        /// their type or meaning. Members are matched by name, so <typeparamref name="TSaved"/> only has to look like
        /// the component did when it was saved.
        /// </summary>
        /// <remarks>
        /// The conversion runs on every component with that name, whatever the age of the save. Register it only for
        /// saves made before the change, going by the version the game keeps for the whole save.
        /// </remarks>
        /// <typeparam name="TSaved">type with the old members; not a <c>[Component]</c> itself, unless it is <typeparamref name="T"/></typeparam>
        /// <typeparam name="T">current component type</typeparam>
        /// <param name="savedName">component name in old saves, which may be the current one</param>
        /// <param name="convert">makes the current component from the old one</param>
        /// <returns>this instance</returns>
        /// <exception cref="ArgumentException"><paramref name="savedName"/> is empty or already has a type or an upgrade</exception>
        /// <exception cref="ArgumentNullException"><paramref name="convert"/> is null</exception>
        public EntityPersistence Upgrade<[DynamicallyAccessedMembers(AotComponentRegistry.ReflectedMembers)] TSaved, T>(string savedName, Func<TSaved, T> convert)
        {
            if (convert == null)
            {
                throw new ArgumentNullException(nameof(convert));
            }

            return AddSavedComponent(savedName, new SavedComponent(typeof(TSaved), typeof(T), saved => convert((TSaved)saved)));
        }

        /// <summary>
        /// Allows values of type <typeparamref name="T"/> in members declared as a base type, an interface or
        /// <see cref="object"/>. A save can only create types allowed this way or declared by a component.
        /// </summary>
        /// <typeparam name="T">exact type of the values</typeparam>
        /// <param name="name">name to save the type under; keep it when the type is renamed</param>
        /// <returns>this instance</returns>
        /// <exception cref="ArgumentException"><paramref name="name"/> is empty, or the name or type is already taken</exception>
        public EntityPersistence AllowType<T>(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("The type needs a name.", nameof(name));
            }

            if (_allowedTypes.ContainsKey(name) || _allowedNames.ContainsKey(typeof(T)))
            {
                throw new ArgumentException($"The name '{name}' or the type '{typeof(T)}' is already registered.", nameof(name));
            }

            _allowedTypes.Add(name, typeof(T));
            _allowedNames.Add(typeof(T), name);
            return this;
        }

        /// <summary>
        /// Saves all entities of the world. Nothing is written to the stream if it fails on a component.
        /// </summary>
        /// <param name="stream">stream to write to</param>
        /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null</exception>
        /// <exception cref="NotSupportedException">a component holds something that cannot be saved; the message names the member</exception>
        public void Save(Stream stream)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            var entities = _world.ToArray();
            var numbers = new Dictionary<Entity, int>(entities.Length);
            foreach (var entity in entities)
            {
                numbers.Add(entity, numbers.Count + 1);
            }

            var writer = new SaveWriter(_world, numbers, _allowedNames);
            var body = writer.Buffer;
            body.WriteInt32(0); // position of the tables, set below
            body.WriteInt32(entities.Length);

            writer.BeginEntity(0);
            WriteGlobals(writer);

            var collector = new ComponentCollector(_world);
            for (var i = 0; i < entities.Length; i++)
            {
                writer.BeginEntity(i + 1);
                WriteEntity(writer, entities[i], collector);
            }

            body.PatchInt32(0, body.Length);
            writer.WriteTables();

            var header = new byte[HeaderSize];
            BinaryPrimitives.WriteInt32LittleEndian(header, Magic);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), FormatVersion);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8), body.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), Crc32.Compute(body.Written));
            stream.Write(header, 0, header.Length);
            body.CopyTo(stream);
        }

        /// <summary>
        /// Replaces all entities and global components of the world with the saved ones. The whole save is read and
        /// checked first: if that fails, the world keeps its entities.
        /// </summary>
        /// <remarks>
        /// Loaded entities are new ones: an <see cref="Entity"/> kept outside of components no longer refers to
        /// anything. DefaultEcs subscriptions fire as usual for the removed and the added entities and components.
        /// </remarks>
        /// <param name="stream">stream to read from</param>
        /// <exception cref="ArgumentNullException"><paramref name="stream"/> is null</exception>
        /// <exception cref="InvalidDataException">the data is no entity save, is damaged, comes from a newer version, or does not fit the component types</exception>
        public void Load(Stream stream)
        {
            if (stream == null)
            {
                throw new ArgumentNullException(nameof(stream));
            }

            var cursor = new SaveCursor(ReadBody(stream));
            var oldEntities = _world.ToArray();
            var newEntities = Array.Empty<Entity>();
            List<LoadedComponent> globals;
            LoadedEntity[] loaded;

            try
            {
                var tables = cursor.ReadInt32();
                newEntities = new Entity[cursor.ReadCount(MinimumEntitySize)];
                CreateEntities(newEntities);
                var reader = new SaveReader(cursor, tables, newEntities, _allowedTypes);

                reader.BeginEntity();
                globals = ReadComponents(reader, null);

                loaded = new LoadedEntity[newEntities.Length];
                var tagSets = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                for (var i = 0; i < loaded.Length; i++)
                {
                    reader.BeginEntity();
                    loaded[i] = ReadEntity(reader, tagSets, globals);
                }

                if (cursor.Position != tables)
                {
                    throw new InvalidDataException("The entity save is damaged: its parts do not line up.");
                }
            }
            catch
            {
                DisposeAll(newEntities);
                throw;
            }

            DisposeAll(oldEntities);
            ApplyGlobals(globals);
            for (var i = 0; i < loaded.Length; i++)
            {
                ApplyComponents(newEntities[i], loaded[i]);
            }

            for (var i = 0; i < loaded.Length; i++)
            {
                foreach (var parent in loaded[i].Parents)
                {
                    var parentEntity = parent;
                    parentEntity.SetAsParentOf(newEntities[i]);
                }

                if (loaded[i].IsDisabled)
                {
                    newEntities[i].Disable();
                }
            }
        }

        private static byte[] ReadBody(Stream stream)
        {
            var header = ReadExactly(stream, HeaderSize);
            if (BinaryPrimitives.ReadInt32LittleEndian(header) != Magic)
            {
                throw new InvalidDataException("The data is not an entity save.");
            }

            var version = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
            if (version <= 0 || version > FormatVersion)
            {
                throw new InvalidDataException(
                    $"The entity save has format version {version}, but this library reads versions 1 to {FormatVersion}. A newer version of the game may have made it.");
            }

            var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8));
            if (length < 0)
            {
                throw new InvalidDataException("The entity save is damaged: its length is negative.");
            }

            var body = ReadExactly(stream, length);
            return Crc32.Compute(body) == BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12))
                ? body
                : throw new InvalidDataException("The entity save is damaged: its checksum does not match.");
        }

        // grows with the data that really arrives, so a wrong length cannot claim memory on its own
        private static byte[] ReadExactly(Stream stream, int length)
        {
            var bytes = new byte[Math.Min(length, 1 << 20)];
            var filled = 0;
            while (filled < length)
            {
                if (filled == bytes.Length)
                {
                    Array.Resize(ref bytes, (int)Math.Min(length, bytes.Length * 2L));
                }

                var read = stream.Read(bytes, filled, bytes.Length - filled);
                if (read == 0)
                {
                    throw new InvalidDataException("The entity save is damaged: it ends too early.");
                }

                filled += read;
            }

            return bytes;
        }

        private static void WriteComponent(SaveWriter writer, string name, Type type, object? value, ComponentFlags flags)
        {
            writer.WriteSharedText(name);
            writer.Buffer.WriteByte((byte)flags);
            if ((flags & ComponentFlags.SharedWithWorld) == 0)
            {
                writer.WriteComponent(name, value, type);
            }
        }

        private static void WriteTags(SaveWriter writer, in Entity entity)
        {
            if (!entity.Has<TagsComponent>())
            {
                writer.Buffer.WriteInt32(-1);
                return;
            }

            var tags = entity.Tags().ToArray();
            Array.Sort(tags, StringComparer.Ordinal);
            writer.Buffer.WriteInt32(tags.Length);
            foreach (var tag in tags)
            {
                writer.WriteSharedText(tag);
            }
        }

        // entities with the same tags share one set until one of them changes its tags, as after spawning
        private static HashSet<string>? ReadTags(SaveReader reader, Dictionary<string, HashSet<string>> tagSets)
        {
            var count = reader.Cursor.ReadInt32();
            if (count == -1)
            {
                return null;
            }

            reader.Cursor.Seek(reader.Cursor.Position - 4);
            var tags = new string[reader.Cursor.ReadCount(4)];
            for (var i = 0; i < tags.Length; i++)
            {
                tags[i] = reader.ReadSharedText();
            }

            var key = string.Join("\0", tags);
            if (!tagSets.TryGetValue(key, out var tagSet))
            {
                tagSet = new HashSet<string>(tags, StringComparer.OrdinalIgnoreCase);
                tagSets.Add(key, tagSet);
            }

            return tagSet;
        }

        private static void ApplyComponents(in Entity entity, LoadedEntity loaded)
        {
            if (loaded.Tags != null)
            {
                entity.Set(new TagsComponent { Value = new TagSet(loaded.Tags) });
            }

            foreach (var component in loaded.Components)
            {
                if ((component.Flags & ComponentFlags.SharedWithWorld) != 0)
                {
                    component.Accessor.TryLinkToWorld(entity.World, entity);
                    continue;
                }

                component.Accessor.Set(entity, component.Value);
                if ((component.Flags & ComponentFlags.Disabled) != 0)
                {
                    component.Accessor.Disable(entity);
                }
            }
        }

        private static void DisposeAll(Entity[] entities)
        {
            foreach (var entity in entities)
            {
                // disposing a parent has already disposed its children
                if (entity.IsAlive)
                {
                    entity.Dispose();
                }
            }
        }

        private void WriteGlobals(SaveWriter writer)
        {
            var countPosition = writer.Buffer.Length;
            var count = 0;
            writer.Buffer.WriteInt32(0);
            foreach (var (name, type) in _registry.GetGlobalComponentTypes())
            {
                if (IsIgnored(type, name) || !ComponentAccessor.For(type).TryGetFromWorld(_world, out var value))
                {
                    continue;
                }

                WriteComponent(writer, name, type, value, ComponentFlags.None);
                count++;
            }

            writer.Buffer.PatchInt32(countPosition, count);
        }

        private void WriteEntity(SaveWriter writer, in Entity entity, ComponentCollector collector)
        {
            var body = writer.Buffer;
            body.WriteByte(entity.IsEnabled() ? (byte)0 : (byte)1);

            var parents = entity.GetParents();
            body.WriteInt32(parents.Count);
            foreach (var parent in parents)
            {
                writer.WriteEntityNumber(parent);
            }

            WriteTags(writer, entity);

            collector.Collect(entity);
            var components = new List<(string Name, Type Type, object? Value, ComponentFlags Flags)>(collector.Components.Count);
            foreach (var (type, value, flags) in collector.Components)
            {
                if (type == typeof(TagsComponent) || EntityExtension.IsHierarchyComponent(type) || _ignoredTypes.Contains(type))
                {
                    continue;
                }

                if (!_registry.TryGetComponentName(type, out var name))
                {
                    throw new NotSupportedException(
                        $"Cannot save component '{type}' of {entity}: it has no component name. Mark the type with [Component], or leave it out with {nameof(Ignore)}<{type.Name}>().");
                }

                if (!_ignoredNames.Contains(name))
                {
                    components.Add((name, type, value, flags));
                }
            }

            // DefaultEcs lists components in the order the process first used their types, which is no property of the world
            components.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
            body.WriteInt32(components.Count);
            foreach (var (name, type, value, flags) in components)
            {
                WriteComponent(writer, name, type, value, flags);
            }
        }

        private LoadedEntity ReadEntity(SaveReader reader, Dictionary<string, HashSet<string>> tagSets, List<LoadedComponent> globals)
        {
            var isDisabled = reader.Cursor.ReadByte() != 0;
            var parents = new Entity[reader.Cursor.ReadCount(4)];
            for (var i = 0; i < parents.Length; i++)
            {
                parents[i] = reader.ReadEntity();
                if (!parents[i].IsAlive)
                {
                    throw new InvalidDataException("The entity save is damaged: an entity has a parent that does not exist.");
                }
            }

            var tags = ReadTags(reader, tagSets);
            return new LoadedEntity(isDisabled, parents, tags, ReadComponents(reader, globals));
        }

        private List<LoadedComponent> ReadComponents(SaveReader reader, List<LoadedComponent>? globals)
        {
            var count = reader.Cursor.ReadCount(MinimumComponentSize);
            var components = new List<LoadedComponent>(count);
            for (var i = 0; i < count; i++)
            {
                var name = reader.ReadSharedText();
                var flags = (ComponentFlags)reader.Cursor.ReadByte();
                var isShared = (flags & ComponentFlags.SharedWithWorld) != 0;
                if (_ignoredNames.Contains(name))
                {
                    if (!isShared)
                    {
                        reader.SkipComponent();
                    }

                    continue;
                }

                if (!_savedComponents.TryGetValue(name, out var saved))
                {
                    if (!_registry.TryGetComponentType(name, out var type))
                    {
                        throw new InvalidDataException(
                            $"The entity save has a component '{name}', but there is no such component type. Before loading, call {nameof(Rename)}<T>(\"{name}\") if it was renamed or {nameof(Ignore)}(\"{name}\") if it was removed.");
                    }

                    saved = new SavedComponent(type!, type!, null);
                }

                var accessor = ComponentAccessor.For(saved.Type);
                if (isShared && globals?.Exists(global => global.Accessor == accessor) != true)
                {
                    throw new InvalidDataException($"The entity save is damaged: it has no global component '{name}'.");
                }

                components.Add(new LoadedComponent(accessor, isShared ? null : reader.ReadComponent(name, saved.SavedType, saved.Convert), flags));
            }

            return components;
        }

        private void ApplyGlobals(List<LoadedComponent> globals)
        {
            foreach (var (name, type) in _registry.GetGlobalComponentTypes())
            {
                var accessor = ComponentAccessor.For(type);
                if (!IsIgnored(type, name) && !globals.Exists(global => global.Accessor == accessor))
                {
                    accessor.RemoveFromWorld(_world);
                }
            }

            foreach (var global in globals)
            {
                global.Accessor.SetOnWorld(_world, global.Value);
            }
        }

        private EntityPersistence AddSavedComponent(string savedName, SavedComponent component)
        {
            if (string.IsNullOrWhiteSpace(savedName) || _savedComponents.ContainsKey(savedName))
            {
                throw new ArgumentException($"The component name '{savedName}' is empty or already has a type or an upgrade.", nameof(savedName));
            }

            _savedComponents.Add(savedName, component);
            return this;
        }

        private bool IsIgnored(Type type, string name) => _ignoredTypes.Contains(type) || _ignoredNames.Contains(name);

        // fills the array in the order in which the world lists its entities, so that saving again gives the same bytes
        private void CreateEntities(Entity[] entities)
        {
            for (var i = 0; i < entities.Length; i++)
            {
                entities[i] = _world.CreateEntity();
            }

            var created = new HashSet<Entity>(entities);
            var next = 0;
            foreach (var entity in _world)
            {
                if (created.Contains(entity))
                {
                    entities[next++] = entity;
                }
            }
        }

        private readonly struct SavedComponent
        {
            public readonly Type SavedType;
            public readonly Type Type;
            public readonly Func<object, object?>? Convert;

            public SavedComponent(Type savedType, Type type, Func<object, object?>? convert)
            {
                SavedType = savedType;
                Type = type;
                Convert = convert;
            }
        }

        private readonly struct LoadedComponent
        {
            public readonly ComponentAccessor Accessor;
            public readonly object? Value;
            public readonly ComponentFlags Flags;

            public LoadedComponent(ComponentAccessor accessor, object? value, ComponentFlags flags)
            {
                Accessor = accessor;
                Value = value;
                Flags = flags;
            }
        }

        private readonly struct LoadedEntity
        {
            public readonly bool IsDisabled;
            public readonly Entity[] Parents;
            public readonly HashSet<string>? Tags;
            public readonly List<LoadedComponent> Components;

            public LoadedEntity(bool isDisabled, Entity[] parents, HashSet<string>? tags, List<LoadedComponent> components)
            {
                IsDisabled = isDisabled;
                Parents = parents;
                Tags = tags;
                Components = components;
            }
        }
    }
}
