using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace RoguelikeToolkit.Entities.Factory
{
    /// <summary>
    /// Decides whether copying a value is enough to hand it to another entity, i.e. nothing mutable is reachable from it.
    /// </summary>
    internal static class ImmutableTypes
    {
        private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly ConcurrentDictionary<Type, bool> Cache = new();

        /// <summary>
        /// Checks whether instances of <paramref name="type"/> can be shared between entities. Conservative: false when unsure.
        /// </summary>
        /// <param name="type">type to check</param>
        /// <returns>true if the type is known to hold no mutable state behind a reference</returns>
        public static bool Contains(Type type) => Cache.GetOrAdd(type, static t => Check(t));

        private static bool Check(Type type)
        {
            if (type.IsPrimitive || type.IsEnum ||
                type == typeof(string) || type == typeof(decimal) || type == typeof(Guid) ||
                type == typeof(TimeSpan) || type == typeof(DateTime) || type == typeof(DateTimeOffset) ||
                type == typeof(Uri) || type == typeof(Version) || type == typeof(Dice))
            {
                return true;
            }

            // AOT linkers may strip field metadata, and a field we cannot see could be a mutable reference
            return type.IsValueType && RuntimeFeature.IsDynamicCodeSupported &&
                   type.GetFields(InstanceFields).All(field => Contains(field.FieldType));
        }
    }
}
