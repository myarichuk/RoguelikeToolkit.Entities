using System.Collections.Concurrent;

namespace RoguelikeToolkit.Entities
{
    /// <summary>
    /// Process-wide parsers that turn template strings into component member values of non-primitive types.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Template values convert in this order: already assignable; a parser registered here for the member type
    /// (it receives the scalar as written in the template); enums (name, case-insensitive, or underlying number); primitives, <see cref="string"/> and
    /// <see cref="decimal"/> (invariant culture, range-checked, fractional values never truncated into integers);
    /// <see cref="Guid"/>, <see cref="TimeSpan"/>, <see cref="DateTime"/>, <see cref="DateTimeOffset"/>,
    /// <see cref="Uri"/> and <see cref="Version"/> from strings. Anything else fails with
    /// <see cref="InvalidCastException"/> naming the member type, so a missing parser is found at the first spawn.
    /// </para>
    /// <para>
    /// <see cref="Dice"/> is registered out of the box. Scripting packages register their script types through
    /// <see cref="Register{T}(Func{string, T})"/> as well. A parser runs on every spawn that sets the member: cache
    /// inside it when the parsed value is immutable and parsing is not trivial. Register parsers before the first spawn:
    /// templates are compiled on first use, and members converted without a parser by then are not converted again.
    /// </para>
    /// </remarks>
    public static class TemplateValueParsers
    {
        private static readonly ConcurrentDictionary<Type, Func<string, object>> Parsers = new();
        private static readonly ConcurrentDictionary<Type, Func<object, string>> Formats = new();
        private static readonly ConcurrentDictionary<string, Dice> DiceCache = new(StringComparer.Ordinal);

        private static readonly Func<string, object> SharedDiceParser =
            static source => DiceCache.GetOrAdd(source, static s => Dice.Parse(s));

        static TemplateValueParsers()
        {
            Parsers[typeof(Dice)] = SharedDiceParser;
            Formats[typeof(Dice)] = static dice => ((Dice)dice).Expression;
        }

        /// <summary>
        /// Registers (or replaces) the parser for template strings assigned to members of type <typeparamref name="T"/>
        /// (and <c>Nullable&lt;T&gt;</c>). Thread-safe; registering again replaces the previous parser.
        /// </summary>
        /// <typeparam name="T">member type the parser produces</typeparam>
        /// <param name="parse">parser; throw (typically <see cref="FormatException"/>) on invalid input, never return null</param>
        /// <exception cref="ArgumentNullException"><paramref name="parse"/> is null</exception>
        public static void Register<T>(Func<string, T> parse)
            where T : notnull
        {
            if (parse == null)
            {
                throw new ArgumentNullException(nameof(parse));
            }

            Parsers[typeof(T)] = source => parse(source);
        }

        /// <summary>
        /// Registers (or replaces) the parser together with its reverse, so that <see cref="Persistence.EntityPersistence"/>
        /// saves values of type <typeparamref name="T"/> as text and loads them through the parser. Meant for immutable
        /// values: loading may share one instance where the saved world had several equal ones.
        /// </summary>
        /// <typeparam name="T">member type the parser produces</typeparam>
        /// <param name="parse">parser; throw (typically <see cref="FormatException"/>) on invalid input, never return null</param>
        /// <param name="format">returns text from which <paramref name="parse"/> makes an equal value; must never return null</param>
        /// <exception cref="ArgumentNullException"><paramref name="parse"/> or <paramref name="format"/> is null</exception>
        public static void Register<T>(Func<string, T> parse, Func<T, string> format)
            where T : notnull
        {
            if (format == null)
            {
                throw new ArgumentNullException(nameof(format));
            }

            Register(parse);
            Formats[typeof(T)] = value => format((T)value);
        }

        /// <summary>
        /// Removes the parser for <typeparamref name="T"/>, if any.
        /// </summary>
        /// <typeparam name="T">member type</typeparam>
        /// <returns>true if a parser was removed</returns>
        public static bool Unregister<T>()
        {
            Formats.TryRemove(typeof(T), out _);
            return Parsers.TryRemove(typeof(T), out _);
        }

        /// <summary>
        /// Checks whether a parser is registered for <paramref name="type"/>.
        /// </summary>
        /// <param name="type">member type</param>
        /// <returns>true if template strings can be parsed into <paramref name="type"/></returns>
        public static bool IsRegistered(Type type) => type != null && Parsers.ContainsKey(type);

        /// <summary>
        /// Checks whether strings for <paramref name="type"/> have to be parsed again for every spawned entity. True for
        /// every registered parser except the built-in dice one, whose result is known to be immutable.
        /// </summary>
        /// <param name="type">member type (already unwrapped from <c>Nullable&lt;T&gt;</c>)</param>
        /// <returns>true if the parser has to run per spawn</returns>
        internal static bool RunsPerSpawn(Type type) =>
            TryGet(type, out var parse) && !ReferenceEquals(parse, SharedDiceParser);

        /// <summary>
        /// Looks up the parser for <paramref name="type"/>.
        /// </summary>
        /// <param name="type">member type (already unwrapped from <c>Nullable&lt;T&gt;</c>)</param>
        /// <param name="parse">the parser</param>
        /// <returns>true if found</returns>
        internal static bool TryGet(Type type, out Func<string, object> parse) => Parsers.TryGetValue(type, out parse!);

        /// <summary>
        /// Looks up the text format for <paramref name="type"/>.
        /// </summary>
        /// <param name="type">exact type of a value</param>
        /// <param name="format">returns text the parser of the type understands</param>
        /// <returns>true if found</returns>
        internal static bool TryGetFormat(Type type, out Func<object, string> format) => Formats.TryGetValue(type, out format!);
    }
}
