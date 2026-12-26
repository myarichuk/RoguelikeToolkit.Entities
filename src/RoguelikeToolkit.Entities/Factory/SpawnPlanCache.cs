using System.Collections.Concurrent;
using RoguelikeToolkit.Entities.Extensions;

namespace RoguelikeToolkit.Entities.Factory
{
    /// <summary>
    /// Compiles templates into <see cref="SpawnPlan"/>s on first use and keeps them. Everything that can be wrong with a
    /// template (missing base, unknown component, inconvertible value, embedding cycle) surfaces here, before any entity
    /// exists. Failures are not cached.
    /// </summary>
    internal sealed class SpawnPlanCache
    {
        private readonly ConcurrentDictionary<EntityTemplate, SpawnPlan> _plans =
            new(ReferenceEqualityComparer<EntityTemplate>.Instance);

        private readonly EntityInheritanceResolver _inheritanceResolver;
        private readonly ComponentTypeRegistry _componentTypeRegistry = new();
        private readonly ComponentFactory _componentFactory = new();

        /// <summary>
        /// Initializes a new instance of the <see cref="SpawnPlanCache"/> class.
        /// </summary>
        /// <param name="inheritanceResolver">resolves the templates to compile</param>
        public SpawnPlanCache(EntityInheritanceResolver inheritanceResolver) =>
            _inheritanceResolver = inheritanceResolver;

        /// <summary>
        /// Returns the plan for a template, compiling it (and its children) on first use.
        /// </summary>
        /// <param name="template">template as stored, inheritance not applied</param>
        /// <returns>the plan</returns>
        /// <exception cref="InvalidOperationException">the template cannot be spawned</exception>
        public SpawnPlan Get(EntityTemplate template) =>
            _plans.TryGetValue(template, out var plan)
                ? plan
                : Compile(template, new HashSet<EntityTemplate>(ReferenceEqualityComparer<EntityTemplate>.Instance));

        /// <summary>
        /// Drops all plans and resolved templates.
        /// </summary>
        public void Clear()
        {
            _inheritanceResolver.InvalidateCache();
            _plans.Clear();
        }

        private SpawnPlan Compile(EntityTemplate template, HashSet<EntityTemplate> embeddingChain)
        {
            // Tracked by reference: a child may legitimately share its parent's name.
            if (!embeddingChain.Add(template))
            {
                throw new InvalidOperationException(
                    $"Cyclic embedded template reference detected (template = '{template.Name ?? "<unnamed>"}'). Check the embedded template hierarchy for a loop.");
            }

            var effective = _inheritanceResolver.GetEffectiveTemplate(template);
            var components = effective.Components.Select(component => CompileComponent(effective, component)).ToArray();
            var children = effective.EmbeddedTemplates
                .Select(child => _plans.TryGetValue(child, out var known) ? known : Compile(child, embeddingChain))
                .ToArray();

            embeddingChain.Remove(template);
            return _plans.GetOrAdd(template, new SpawnPlan(effective.TagSet, components, children));
        }

        private SpawnPlan.ComponentStep CompileComponent(EntityTemplate template, KeyValuePair<string, object> component)
        {
            var templateName = template.Name ?? "<unnamed>";
            if (!_componentTypeRegistry.TryGetComponentType(component.Key, out var type) || type == null)
            {
                throw new InvalidOperationException(
                    $"Component type '{component.Key}' in template '{templateName}' is not registered. Check the spelling of the component name in the template.");
            }

            var blueprint = component.Value switch
            {
                null => throw new InvalidOperationException(
                    $"Component '{component.Key}' in template '{templateName}' has a null value. Check whether the template schema is correct."),
                string or ValueType => _componentFactory.CompileValueComponent(type, component.Value),
                Dictionary<object, object> properties => _componentFactory.CompileComponent(type, properties),
                _ => throw new InvalidOperationException(
                    $"Invalid data for component '{component.Key}' in template '{templateName}': expected a mapping of property names to values, or a single value."),
            };

            return new SpawnPlan.ComponentStep(type, blueprint);
        }
    }
}
