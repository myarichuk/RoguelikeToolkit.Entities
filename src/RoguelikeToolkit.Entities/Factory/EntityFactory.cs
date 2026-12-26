using DefaultEcs;
using RoguelikeToolkit.Entities.Exceptions;
using RoguelikeToolkit.Entities.Extensions;
using RoguelikeToolkit.Entities.Repository;

namespace RoguelikeToolkit.Entities.Factory;

/// <summary>
/// A factory class that constructs entities according to the defined templates.
/// The first spawn of a template compiles it: inheritance is resolved, component types are looked up and values are
/// converted once (see <see cref="SpawnPlan"/>). Later spawns only create the entity and set its components.
/// </summary>
public class EntityFactory
{
    private readonly EntityTemplateRepository _entityRepository;
    private readonly SpawnPlanCache _spawnPlans;
    private readonly World _world;

    /// <summary>
    /// Initializes a new instance of the <see cref="EntityFactory"/> class
    /// </summary>
    /// <param name="entityRepository">template repository that is used to fetch entity templates as needed</param>
    /// <param name="world">DefaultEcs <see cref="World"/> object that creates the <see cref="Entity"/> instances themselves</param>
    /// <exception cref="ArgumentNullException">entityRepository or world parameter is null.</exception>
    public EntityFactory(EntityTemplateRepository entityRepository, World world)
    {
        ArgumentGuard.ThrowIfNull(entityRepository, nameof(entityRepository));
        ArgumentGuard.ThrowIfNull(world, nameof(world));

        _entityRepository = entityRepository;
        _world = world;
        _spawnPlans = new SpawnPlanCache(new EntityInheritanceResolver(_entityRepository.TryGetByName));
    }

    /// <summary>
    /// Clears everything cached for spawning (resolved and compiled templates). Plain loading of new templates
    /// never requires this (repositories reject duplicate names); call it after mutating a loaded
    /// template or to reclaim memory (e.g. on mod unload / hot-reload).
    /// </summary>
    public void InvalidateEffectiveTemplateCache() =>
        _spawnPlans.Clear();

    /// <summary>
    /// Compiles every template in the repository without spawning anything, so that mistakes show up at startup and not
    /// when a template is first spawned: missing base templates, unknown components, values that do not convert, and
    /// cycles. Template properties that match no member still only warn through <see cref="EntityDiagnostics"/>.
    /// Call it after loading and after registering parsers; the work is reused by later spawns.
    /// </summary>
    /// <exception cref="AggregateException">one or more templates cannot be spawned; one inner exception per template</exception>
    public void ValidateTemplates()
    {
        var errors = new List<Exception>();
        foreach (var templateName in _entityRepository.TemplateNames)
        {
            try
            {
                if (_entityRepository.TryGetByName(templateName, out var template))
                {
                    _spawnPlans.Get(template);
                }
            }
            catch (Exception e)
            {
                errors.Add(new InvalidOperationException($"Template '{templateName}' cannot be spawned. Reason: {e.Message}", e));
            }
        }

        if (errors.Count > 0)
        {
            throw new AggregateException($"{errors.Count} template(s) cannot be spawned.", errors);
        }
    }

    /// <summary>
    /// Check whether specific <paramref name="entityName"/> exists in the repository or not
    /// </summary>
    /// <param name="entityName">name of the entity template to check for</param>
    /// <returns>true if exists, false otherwise</returns>
    /// <exception cref="FailedToParseException">The template seems to be loaded but it is null, probably due to parsing errors.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="entityName"/> is <see langword="null"/></exception>
    public bool HasTemplateFor(string entityName)
    {
        ArgumentGuard.ThrowIfNull(entityName, nameof(entityName));

        return _entityRepository.TryGetByName(entityName, out _);
    }

    /// <summary>
    /// Try create entity from a specified template
    /// </summary>
    /// <param name="entityName">name of the entity template to use</param>
    /// <param name="entity"><see cref="Entity"/> instance - result of the construction</param>
    /// <returns>true if creation succeeded, false otherwise</returns>
    /// <exception cref="ArgumentNullException">templateName is <see langword="null"/></exception>
    /// <exception cref="FailedToParseException">The template seems to be loaded but it is null, probably due to parsing errors.</exception>
    public bool TryCreate(string entityName, out Entity entity)
    {
        ArgumentGuard.ThrowIfNull(entityName, nameof(entityName));

        entity = default;
        return _entityRepository.TryGetByName(entityName, out var rootTemplate) &&
               TryCreate(rootTemplate, out entity);
    }

    /// <summary>
    /// Try create entity from a specified template
    /// </summary>
    /// <param name="rootTemplate">entity template to use</param>
    /// <param name="entity"><see cref="Entity"/> instance - result of the construction</param>
    /// <returns>true if creation succeeded, false otherwise</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rootTemplate"/> is <see langword="null"/></exception>
    internal bool TryCreate(EntityTemplate rootTemplate, out Entity entity)
    {
        ArgumentGuard.ThrowIfNull(rootTemplate, nameof(rootTemplate));

        entity = _spawnPlans.Get(rootTemplate).Spawn(_world);
        return true;
    }
}
