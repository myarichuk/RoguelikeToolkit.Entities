using DefaultEcs;
using RoguelikeToolkit.Entities.Components;
using RoguelikeToolkit.Entities.Extensions;

namespace RoguelikeToolkit.Entities.Factory
{
    /// <summary>
    /// A template reduced to what spawning needs: tags, components with converted values, and the plans of its children.
    /// Immutable; built once per template by <see cref="SpawnPlanCache"/>.
    /// </summary>
    internal sealed class SpawnPlan
    {
        private readonly HashSet<string> _tags;
        private readonly ComponentStep[] _components;
        private readonly SpawnPlan[] _children;

        /// <summary>
        /// Initializes a new instance of the <see cref="SpawnPlan"/> class.
        /// </summary>
        /// <param name="tags">tags shared by the spawned entities; must not change afterwards</param>
        /// <param name="components">components to set</param>
        /// <param name="children">plans of the direct children</param>
        public SpawnPlan(HashSet<string> tags, ComponentStep[] components, SpawnPlan[] children)
        {
            _tags = tags;
            _components = components;
            _children = children;
        }

        /// <summary>
        /// Creates the entity and its children. On failure nothing stays in the world.
        /// </summary>
        /// <param name="world">world to spawn into</param>
        /// <returns>the root entity</returns>
        public Entity Spawn(World world)
        {
            var entity = world.CreateEntity();
            try
            {
                if (_tags.Count > 0)
                {
                    entity.Set(new TagsComponent { Value = new TagSet(_tags) });
                }

                foreach (var component in _components)
                {
                    component.Apply(world, entity);
                }

                foreach (var child in _children)
                {
                    entity.SetAsParentOf(child.Spawn(world));
                }

                return entity;
            }
            catch
            {
                // takes the children created so far with it
                entity.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Sets one component on a spawned entity.
        /// </summary>
        internal sealed class ComponentStep
        {
            private readonly Type _type;
            private readonly ComponentAccessor _accessor;
            private readonly ComponentBlueprint _blueprint;
            private readonly bool _isGlobal;
            private readonly object? _prototype;

            /// <summary>
            /// Initializes a new instance of the <see cref="ComponentStep"/> class.
            /// </summary>
            /// <param name="type">component type</param>
            /// <param name="blueprint">component with its values</param>
            public ComponentStep(Type type, ComponentBlueprint blueprint)
            {
                _type = type;
                _accessor = ComponentAccessor.For(type);
                _blueprint = blueprint;
                _isGlobal = type.IsGlobalComponentType();

                // Setting a struct copies it, so one boxed instance serves every spawn as long as the copies share
                // nothing mutable. Judged by the type's fields and not only by the template's values, because a property
                // setter may have allocated something.
                if (type.IsValueType && blueprint.HasOnlyConstants && (_accessor.IsReferenceFree || ImmutableTypes.Contains(type)))
                {
                    _prototype = blueprint.Create();
                }
            }

            /// <summary>
            /// Sets the component. Global components are first-write-wins: the first spawn sets the world's copy and
            /// every entity links to it.
            /// </summary>
            /// <param name="world">world of the entity</param>
            /// <param name="entity">entity to modify</param>
            public void Apply(World world, in Entity entity)
            {
                if (!_isGlobal)
                {
                    _accessor.Set(entity, _prototype ?? _blueprint.Create());
                    return;
                }

                if (_accessor.TryLinkToWorld(world, entity))
                {
                    if (EntityDiagnostics.WarningHandler != null)
                    {
                        EntityDiagnostics.Warn(
                            $"Global component '{_type.FullName}' is already set on the world; the value from this spawn was ignored (first write wins). " +
                            "Remove the duplicate global component from the template if the warning is unexpected.");
                    }

                    return;
                }

                _accessor.SetOnWorld(world, _prototype ?? _blueprint.Create());
                _accessor.TryLinkToWorld(world, entity);
            }
        }
    }
}
