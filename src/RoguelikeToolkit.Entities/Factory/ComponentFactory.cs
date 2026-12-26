using System.Collections.Concurrent;
using RoguelikeToolkit.Entities.Components;
using RoguelikeToolkit.Entities.Extensions;

namespace RoguelikeToolkit.Entities.Factory;

/// <summary>
/// Turns raw template data into <see cref="ComponentBlueprint"/>s: matches template keys to members (case-insensitive) and
/// converts the values, once. Template properties that match no member are reported via <see cref="EntityDiagnostics"/>
/// (likely typos).
/// </summary>
internal class ComponentFactory
{
    private const int MaxListDepth = 64;

    // IValueComponent{T} payload types are per-type constants; calling GetInterfaces() per instance was pure overhead.
    private static readonly ConcurrentDictionary<Type, Type> ValueComponentPayloadCache = new();

    /// <summary>
    /// Compile a component that is a single value, see <see cref="IValueComponent{TValue}"/>.
    /// </summary>
    /// <param name="componentType">component type</param>
    /// <param name="objectData">the value, typically received from YamlDotNet deserialization</param>
    /// <returns>blueprint of the component</returns>
    /// <exception cref="ArgumentNullException"><paramref name="objectData"/> is <see langword="null"/></exception>
    /// <exception cref="ArgumentException"><paramref name="componentType"/> is not a value component</exception>
    public ComponentBlueprint CompileValueComponent(Type componentType, object objectData)
    {
        ValidateValueComponentInputThrowIfNeeded(componentType, objectData);

        if (!ComponentMembers.For(componentType).TryGet(nameof(IValueComponent<object>.Value), out var valueMember))
        {
            throw new InvalidOperationException(
                $"Value component '{componentType.FullName}' has no settable '{nameof(IValueComponent<object>.Value)}' property.");
        }

        return new ComponentBlueprint(
            componentType,
            new[] { CompileScalar(valueMember, objectData, GetValueComponentPayloadType(componentType)) });
    }

    /// <summary>
    /// Compile a component (or a nested object) from its template properties.
    /// </summary>
    /// <param name="componentType">type to create</param>
    /// <param name="objectData">property data, typically received from YamlDotNet deserialization</param>
    /// <returns>blueprint of the component</returns>
    /// <exception cref="ArgumentNullException"><paramref name="objectData"/> is <see langword="null"/></exception>
    /// <exception cref="ArgumentException"><paramref name="componentType"/> is a value component</exception>
    public ComponentBlueprint CompileComponent(Type componentType, IReadOnlyDictionary<object, object> objectData)
    {
        ValidateNonValueComponentInputThrowIfNeeded(componentType, objectData);
        var members = ComponentMembers.For(componentType);
        var values = new List<ComponentBlueprint.MemberValue>(objectData.Count);

        foreach (var kvp in BuildKeyIndex(objectData, componentType))
        {
            if (!members.TryGet(kvp.Key, out var member))
            {
                // typo, removed property, or a field instead of a property
                EntityDiagnostics.Warn(
                    $"Component '{componentType.FullName}' has no member for template property '{kvp.Key}'; the value was ignored. Check whether the template schema is correct.");
                continue;
            }

            // an explicit empty value in the template leaves the member at its default
            if (kvp.Value.Value != null)
            {
                values.Add(CompileValue(member, kvp.Value.Value));
            }
        }

        return new ComponentBlueprint(componentType, values.ToArray());
    }

    /// <summary>
    /// Compile a single-value component and create one instance of it.
    /// </summary>
    /// <param name="componentType">Component type to create</param>
    /// <param name="objectData">the value</param>
    /// <param name="instance">resulting instance of the component</param>
    /// <returns>always true; failures throw</returns>
    public bool TryCreateValueInstance(Type componentType, object objectData, out object? instance)
    {
        instance = CompileValueComponent(componentType, objectData).Create();
        return true;
    }

    /// <summary>
    /// Compile a component and create one instance of it.
    /// </summary>
    /// <typeparam name="TComponent">Type of the object to populate with the data</typeparam>
    /// <param name="objectData">Property data, typically received from YamlDotNet deserialization</param>
    /// <param name="instance">resulting instance of the component</param>
    /// <returns>always true; failures throw</returns>
    public bool TryCreateReferenceInstance<TComponent>(IReadOnlyDictionary<object, object> objectData, out TComponent instance)
    {
        instance = (TComponent)CompileComponent(typeof(TComponent), objectData).Create();
        return true;
    }

    private static Type GetValueComponentPayloadType(Type componentType) =>
        ValueComponentPayloadCache.GetOrAdd(
            componentType,
            static type => type.GetValueComponentInterface()?.GenericTypeArguments[0]
            ?? throw new InvalidOperationException("This is not supposed to happen and is likely a bug."));

    private static Dictionary<string, KeyValuePair<object, object>> BuildKeyIndex(
        IReadOnlyDictionary<object, object> objectData, Type componentType)
    {
        var index = new Dictionary<string, KeyValuePair<object, object>>(objectData.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in objectData)
        {
            // Throws InvalidOperationException on non-string keys, same as the old per-member scan did.
            var propertyKey = GetPropertyKeyOrThrow(kvp.Key, componentType, "<template data>");
            if (!index.TryAdd(propertyKey, kvp))
            {
                EntityDiagnostics.Warn(
                    $"Component '{componentType.FullName}' has a duplicate template property '{propertyKey}' (keys differ only by case); the later value was ignored. Check whether the template schema is correct.");
            }
        }

        return index;
    }

    private static void ValidateValueComponentInputThrowIfNeeded(Type componentType, object objectData)
    {
        if (!componentType.IsValueComponentType())
        {
            throw new ArgumentException($"The type doesn't implement IValueComponent<T>", nameof(componentType));
        }

        ArgumentGuard.ThrowIfNull(objectData, nameof(objectData));
    }

    private static void ValidateNonValueComponentInputThrowIfNeeded(Type componentType, IReadOnlyDictionary<object, object> objectData)
    {
        ArgumentGuard.ThrowIfNull(objectData, nameof(objectData));

        if (componentType.IsValueComponentType())
        {
            throw new ArgumentException(
                $"The type implements IValueComponent<T>, use the other overload for correct functionality",
                nameof(componentType));
        }
    }

    private static string GetPropertyKeyOrThrow(object? key, Type componentType, string memberName) =>
        key as string
        ?? throw new InvalidOperationException(
            $"Component '{componentType.FullName}' received a non-string property key ('{key ?? "<null>"}') while resolving member '{memberName}'. Check whether the template schema is correct.");

    private static List<object> CopyList(List<object> source, int depth)
    {
        ThrowIfTooDeep(depth);
        var copy = new List<object>(source.Count);
        foreach (var item in source)
        {
            copy.Add(CopyContainer(item, depth + 1));
        }

        return copy;
    }

    private static object CopyContainer(object value, int depth)
    {
        switch (value)
        {
            case List<object> list:
                return CopyList(list, depth);
            case Dictionary<object, object> map:
                ThrowIfTooDeep(depth);
                var copy = new Dictionary<object, object>(map.Count);
                foreach (var kvp in map)
                {
                    copy.Add(kvp.Key, CopyContainer(kvp.Value, depth + 1));
                }

                return copy;
            default:
                return value;
        }
    }

    // YAML anchors can make a list contain itself; fail instead of overflowing the stack
    private static void ThrowIfTooDeep(int depth)
    {
        if (depth > MaxListDepth)
        {
            throw new InvalidOperationException(
                $"A list in the template is nested deeper than {MaxListDepth} levels. Check whether a YAML anchor refers to itself.");
        }
    }

    private static ComponentBlueprint.MemberValue CompileScalar(ComponentMembers.Member member, object value, Type targetType)
    {
        // converted here even if it has to be repeated per instance, so that bad values fail before anything is spawned
        var converted = TemplateValueConverter.Convert(value, targetType);

        // registered parsers are promised to run on every spawn: they may return something mutable, or roll a value
        return TemplateValueParsers.RunsPerSpawn(Nullable.GetUnderlyingType(targetType) ?? targetType)
            ? new ComponentBlueprint.MemberValue(member, () => TemplateValueConverter.Convert(value, targetType))
            : new ComponentBlueprint.MemberValue(member, converted);
    }

    private ComponentBlueprint.MemberValue CompileValue(ComponentMembers.Member member, object value)
    {
        switch (value)
        {
            case Dictionary<object, object> properties:
                var nested = CompileComponent(member.Type, properties);
                return nested.HasOnlyConstants && ImmutableTypes.Contains(member.Type)
                    ? new ComponentBlueprint.MemberValue(member, nested.Create())
                    : new ComponentBlueprint.MemberValue(member, nested.Create);

            // the template's own list must never reach a component: every spawned entity would share it
            case List<object> list when member.Type.IsInstanceOfType(list):
                CopyList(list, depth: 0);
                return new ComponentBlueprint.MemberValue(member, () => CopyList(list, depth: 0));

            default:
                return CompileScalar(member, value, member.Type);
        }
    }
}
