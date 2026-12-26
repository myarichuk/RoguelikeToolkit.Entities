using System.Runtime.InteropServices;
using DefaultEcs;
using DefaultEcs.Serialization;
using RoguelikeToolkit.Entities.Extensions;

namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// Collects the components of one entity at a time.
    /// </summary>
    internal sealed class ComponentCollector : IComponentReader
    {
        private readonly World _world;

        /// <summary>
        /// Initializes a new instance of the <see cref="ComponentCollector"/> class.
        /// </summary>
        /// <param name="world">world of the entities</param>
        public ComponentCollector(World world) => _world = world;

        /// <summary>
        /// Gets the components of the last entity.
        /// </summary>
        public List<(Type Type, object? Value, ComponentFlags Flags)> Components { get; } = new();

        /// <summary>
        /// Replaces <see cref="Components"/> with the components of <paramref name="entity"/>.
        /// </summary>
        /// <param name="entity">entity to read</param>
        public void Collect(in Entity entity)
        {
            Components.Clear();
            entity.ReadAllComponents(this);
        }

        /// <inheritdoc />
        public void OnRead<T>(in T component, in Entity componentOwner)
        {
            // DefaultEcs reports a component shared with the world as disabled, whatever its state
            var flags = typeof(T).IsGlobalComponentType() && IsWorldCopy<T>(in componentOwner) ? ComponentFlags.SharedWithWorld
                : componentOwner.IsEnabled<T>() ? ComponentFlags.None
                : ComponentFlags.Disabled;

            Components.Add((typeof(T), component, flags));
        }

        // compares addresses, because an entity's own copy of a struct may happen to equal the world's
        private bool IsWorldCopy<T>(in Entity owner) =>
            _world.Has<T>() &&
            MemoryMarshal.CreateReadOnlySpan(ref _world.Get<T>(), 1) ==
            MemoryMarshal.CreateReadOnlySpan(ref owner.Get<T>(), 1);
    }
}
