using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using DefaultEcs;

namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// How values of one type are saved: as a collection, or member by member through its fields. Fields rather than
    /// properties, because get-only and private state is state too and property setters may have side effects.
    /// </summary>
    internal sealed class TypeLayout
    {
        private const BindingFlags DeclaredFields =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private const string BackingFieldSuffix = ">k__BackingField";

        private static readonly ConcurrentDictionary<Type, TypeLayout> Cache = new();

        private readonly Type _type;
        private readonly bool _hasParameterlessConstructor;
        private readonly MethodInfo? _addToSet;
        private readonly PropertyInfo? _comparer;
        private readonly object? _defaultComparer;

        // the generic collections are reached through reflection only, keep them from being trimmed
        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties, typeof(HashSet<>))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties, typeof(Dictionary<,>))]
        [DynamicDependency(DynamicallyAccessedMemberTypes.PublicConstructors, typeof(List<>))]
        private TypeLayout(Type type)
        {
            _type = type;
            Fields = Array.Empty<KeyValuePair<string, FieldInfo>>();
            Collection = GetCollectionKind(type);

            if (Collection != SavedValueKind.Null)
            {
                ElementType = type.IsArray ? type.GetElementType()! : type.GetGenericArguments()[0];
                if (Collection is SavedValueKind.Map)
                {
                    ValueType = type.GetGenericArguments()[1];
                }

                if (Collection is SavedValueKind.Map or SavedValueKind.Set)
                {
                    _comparer = type.GetProperty(nameof(HashSet<int>.Comparer));
                    _defaultComparer = _comparer!.GetValue(Activator.CreateInstance(type));
                    _addToSet = Collection is SavedValueKind.Set ? type.GetMethod(nameof(HashSet<int>.Add)) : null;
                }

                return;
            }

            Unsupported = FindProblem(type);
            if (Unsupported != null)
            {
                return;
            }

            _hasParameterlessConstructor = type.IsValueType || type.GetConstructor(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null) != null;
            Fields = CollectFields(type);
        }

        /// <summary>
        /// Gets the kind of collection the type is, or <see cref="SavedValueKind.Null"/> if it is none.
        /// </summary>
        public SavedValueKind Collection { get; }

        /// <summary>
        /// Gets the type of the items (keys, for a dictionary).
        /// </summary>
        public Type ElementType { get; } = typeof(object);

        /// <summary>
        /// Gets the type of a dictionary's values.
        /// </summary>
        public Type ValueType { get; } = typeof(object);

        /// <summary>
        /// Gets the saved fields with the names they are saved under, sorted by name.
        /// </summary>
        public KeyValuePair<string, FieldInfo>[] Fields { get; }

        /// <summary>
        /// Gets the reason why values of the type cannot be saved, or null.
        /// </summary>
        public string? Unsupported { get; }

        /// <summary>
        /// Returns the cached layout of a type.
        /// </summary>
        /// <param name="type">exact type of a value</param>
        /// <returns>the layout</returns>
        public static TypeLayout For(Type type) => Cache.GetOrAdd(type, static t => new TypeLayout(t));

        /// <summary>
        /// Finds the collection type to create for a member declared as an interface or as <see cref="object"/>.
        /// </summary>
        /// <param name="kind">saved kind of collection</param>
        /// <param name="declared">declared type</param>
        /// <returns>the collection type, or null if none fits</returns>
        public static Type? DefaultCollection(SavedValueKind kind, Type declared)
        {
            var arguments = declared.IsInterface && declared.IsGenericType ? declared.GetGenericArguments() : Type.EmptyTypes;
            Type? result = null;
            if (kind == SavedValueKind.Map)
            {
                result = arguments.Length == 2
                    ? typeof(Dictionary<,>).MakeGenericType(arguments)
                    : typeof(Dictionary<object, object>);
            }
            else if (arguments.Length < 2)
            {
                var element = arguments.Length == 1 ? arguments[0] : typeof(object);
                result = kind switch
                {
                    SavedValueKind.Array => element.MakeArrayType(),
                    SavedValueKind.Set => typeof(HashSet<>).MakeGenericType(element),
                    _ => typeof(List<>).MakeGenericType(element),
                };
            }

            return result != null && declared.IsAssignableFrom(result) ? result : null;
        }

        /// <summary>
        /// Creates an object to fill. A parameterless constructor runs, so that members the save does not know get
        /// the value a new object has.
        /// </summary>
        /// <returns>the new object</returns>
        public object CreateObject() =>
            _hasParameterlessConstructor
                ? Activator.CreateInstance(_type, nonPublic: true)!
                : RuntimeHelpers.GetUninitializedObject(_type);

        /// <summary>
        /// Creates an empty collection.
        /// </summary>
        /// <param name="comparer">comparer of a set or dictionary</param>
        /// <param name="count">number of items an array will hold</param>
        /// <returns>the new collection</returns>
        public object CreateCollection(SavedComparer comparer, int count)
        {
            if (Collection == SavedValueKind.Array)
            {
                return Array.CreateInstance(ElementType, count);
            }

            return comparer == SavedComparer.Default || _comparer == null || ElementType != typeof(string)
                ? Activator.CreateInstance(_type)!
                : Activator.CreateInstance(_type, comparer == SavedComparer.Ordinal ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase)!;
        }

        /// <summary>
        /// Adds an item to a collection made by <see cref="CreateCollection"/>.
        /// </summary>
        /// <param name="collection">an array, list or set</param>
        /// <param name="index">position of the item</param>
        /// <param name="item">the item</param>
        /// <returns>false if a set already has the item</returns>
        public bool AddItem(object collection, int index, object? item)
        {
            if (_addToSet != null)
            {
                return (bool)_addToSet.Invoke(collection, new[] { item })!;
            }

            if (collection is Array array)
            {
                array.SetValue(item, index);
            }
            else
            {
                ((IList)collection).Add(item);
            }

            return true;
        }

        /// <summary>
        /// Identifies the comparer of a set or dictionary.
        /// </summary>
        /// <param name="collection">collection to look at</param>
        /// <returns>the comparer</returns>
        /// <exception cref="NotSupportedException">the comparer is a custom one</exception>
        public SavedComparer GetComparer(object collection)
        {
            var comparer = _comparer!.GetValue(collection);
            if (Equals(comparer, _defaultComparer))
            {
                return SavedComparer.Default;
            }

            if (Equals(comparer, StringComparer.Ordinal))
            {
                return SavedComparer.Ordinal;
            }

            return Equals(comparer, StringComparer.OrdinalIgnoreCase)
                ? SavedComparer.OrdinalIgnoreCase
                : throw new NotSupportedException(
                    $"the collection uses the comparer '{comparer}'; only the default one, {nameof(StringComparer)}.{nameof(StringComparer.Ordinal)} and {nameof(StringComparer)}.{nameof(StringComparer.OrdinalIgnoreCase)} can be saved");
        }

        private static SavedValueKind GetCollectionKind(Type type)
        {
            if (type.IsArray)
            {
                return type.GetArrayRank() == 1 ? SavedValueKind.Array : SavedValueKind.Null;
            }

            var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : null;
            return definition == typeof(List<>) ? SavedValueKind.List
                : definition == typeof(HashSet<>) ? SavedValueKind.Set
                : definition == typeof(Dictionary<,>) ? SavedValueKind.Map
                : SavedValueKind.Null;
        }

        private static string? FindProblem(Type type)
        {
            if (type.IsArray)
            {
                return "multi-dimensional arrays cannot be saved, use a one-dimensional one";
            }

            if (typeof(Delegate).IsAssignableFrom(type))
            {
                return "delegates and event subscriptions cannot be saved, mark the member [field: NonSerialized]";
            }

            if (type.IsPointer || type.IsPrimitive)
            {
                return "native handles and pointers cannot be saved, mark the member [field: NonSerialized]";
            }

            if (type.Assembly == typeof(Entity).Assembly)
            {
                return "DefaultEcs objects other than Entity cannot be saved, mark the member [field: NonSerialized]";
            }

            for (var current = type; current != null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
            {
                if (IsFrameworkType(current) && !IsPlainFrameworkStruct(current))
                {
                    return $"'{current}' has no save format; use an array, List, HashSet or Dictionary, register a text format with " +
                        $"{nameof(TemplateValueParsers)}.{nameof(TemplateValueParsers.Register)}, or mark the member [field: NonSerialized]";
                }

                if (current.GetFields(DeclaredFields).Any(field => field.IsDefined(typeof(FixedBufferAttribute), false)) ||
                    current.GetCustomAttributesData().Any(data => data.AttributeType.Name == "InlineArrayAttribute"))
                {
                    return "fixed-size buffers cannot be saved, use an array";
                }
            }

            return null;
        }

        private static bool IsFrameworkType(Type type) =>
            type.Namespace is { } name &&
            (name == "System" || name.StartsWith("System.", StringComparison.Ordinal) || name.StartsWith("Microsoft.", StringComparison.Ordinal));

        // Vector2, ValueTuple and friends: public fields are a contract. Private ones may be named differently on
        // another runtime, and a save must not depend on that.
        private static bool IsPlainFrameworkStruct(Type type)
        {
            var fields = type.IsValueType ? type.GetFields(DeclaredFields) : Array.Empty<FieldInfo>();
            return fields.Length > 0 && Array.TrueForAll(fields, static field => field.IsPublic);
        }

        private static KeyValuePair<string, FieldInfo>[] CollectFields(Type type)
        {
            var fields = new SortedDictionary<string, FieldInfo>(StringComparer.Ordinal);
            for (var current = type; current != null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
            {
                foreach (var field in current.GetFields(DeclaredFields))
                {
#pragma warning disable SYSLIB0050 // the flag [NonSerialized] sets is all that is needed here, not the old formatters
                    if (field.IsNotSerialized)
#pragma warning restore SYSLIB0050
                    {
                        continue;
                    }

                    // the backing field of an auto-property is saved under the property's name
                    var name = field.Name.EndsWith(BackingFieldSuffix, StringComparison.Ordinal)
                        ? field.Name.Substring(1, field.Name.Length - BackingFieldSuffix.Length - 1)
                        : field.Name;
                    fields.Add(fields.ContainsKey(name) ? $"{current.FullName}.{name}" : name, field);
                }
            }

            return fields.ToArray();
        }
    }
}
