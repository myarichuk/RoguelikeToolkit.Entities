using System.Globalization;
using System.Runtime.CompilerServices;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;

namespace RoguelikeToolkit.Entities.Repository
{
    /// <summary>
    /// Remembers how an unquoted scalar was written when its typed value cannot reproduce it (<c>007</c>, <c>1.10</c>,
    /// <c>0x1F</c>). YAML types a scalar before anyone knows which member it is meant for; a string member needs the
    /// text, not the number.
    /// </summary>
    /// <remarks>
    /// Keyed by the identity of the boxed value the deserializer produced, so templates still expose plain numbers and
    /// booleans. Values that print back to the same text (the common case) are not recorded.
    /// </remarks>
    internal static class ScalarSourceText
    {
        private static readonly ConditionalWeakTable<object, string> SourceText = new();

        /// <summary>
        /// Returns the text a scalar was written as, or its invariant representation when it did not come from a template file.
        /// </summary>
        /// <param name="value">scalar value</param>
        /// <returns>text of the scalar</returns>
        public static string Get(object value) =>
            value as string ?? (SourceText.TryGetValue(value, out var text) ? text : Format(value));

        private static string Format(object value) =>
            value is bool boolean ? (boolean ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

        /// <summary>
        /// Wraps YamlDotNet's scalar deserializer and records the source text of the values it converts.
        /// </summary>
        internal sealed class RecordingDeserializer : INodeDeserializer
        {
            private readonly INodeDeserializer _inner;

            /// <summary>
            /// Initializes a new instance of the <see cref="RecordingDeserializer"/> class.
            /// </summary>
            /// <param name="inner">deserializer that converts the scalars</param>
            public RecordingDeserializer(INodeDeserializer inner) => _inner = inner;

            /// <inheritdoc />
            public bool Deserialize(IParser reader, Type expectedType, Func<IParser, Type, object?> nestedObjectDeserializer, out object? value, ObjectDeserializer rootDeserializer)
            {
                var source = reader.Accept<Scalar>(out var scalar) ? scalar.Value : null;
                if (!_inner.Deserialize(reader, expectedType, nestedObjectDeserializer, out value, rootDeserializer))
                {
                    return false;
                }

                if (source != null && value is ValueType && Format(value) != source)
                {
                    SourceText.Remove(value);
                    SourceText.Add(value, source);
                }

                return true;
            }
        }
    }
}
