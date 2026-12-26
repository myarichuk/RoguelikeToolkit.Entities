using System.Runtime.CompilerServices;
using DefaultEcs;

namespace RoguelikeToolkit.Entities.Factory
{
    /// <summary>
    /// Closed accessor for one component type.
    /// </summary>
    /// <typeparam name="T">component type</typeparam>
    internal sealed class ComponentAccessor<T> : ComponentAccessor
    {
        /// <inheritdoc />
        public override bool IsReferenceFree => !RuntimeHelpers.IsReferenceOrContainsReferences<T>();

        /// <inheritdoc />
        public override bool Has(in Entity entity) => entity.Has<T>();

        /// <inheritdoc />
        public override object? Get(in Entity entity) =>
            entity.Has<T>()
                ? entity.Get<T>()
                : throw new InvalidOperationException($"Entity does not have a component of type '{typeof(T).FullName}'.");

        /// <inheritdoc />
        public override void Remove(in Entity entity) => entity.Remove<T>();

        /// <inheritdoc />
        public override void Set(in Entity entity, object? componentInstance) =>
            entity.Set((T)componentInstance!);

        /// <inheritdoc />
        public override bool TryLinkToWorld(World world, in Entity entity)
        {
            if (!world.Has<T>())
            {
                return false;
            }

            entity.SetSameAsWorld<T>();
            return true;
        }

        /// <inheritdoc />
        public override void SetOnWorld(World world, object? componentInstance) =>
            world.Set((T)componentInstance!);

        /// <inheritdoc />
        public override bool TryGetFromWorld(World world, out object? component)
        {
            var isPresent = world.Has<T>();
            component = isPresent ? world.Get<T>() : null;
            return isPresent;
        }

        /// <inheritdoc />
        public override void RemoveFromWorld(World world) => world.Remove<T>();

        /// <inheritdoc />
        public override void Disable(in Entity entity) => entity.Disable<T>();
    }
}
