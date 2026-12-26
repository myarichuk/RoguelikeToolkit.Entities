using System.Globalization;
using RoguelikeToolkit.Entities.Factory;

namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// Values that are saved as text: enums by name, types with a registered text format, and a few BCL types.
    /// </summary>
    internal static class SavedText
    {
        /// <summary>
        /// Formats a value whose type is saved as text.
        /// </summary>
        /// <param name="value">value to format</param>
        /// <param name="type">exact type of the value</param>
        /// <param name="isShared">true if many values are expected to have the same text</param>
        /// <returns>the text, or null if the type is not saved as text</returns>
        public static string? TryFormat(object value, Type type, out bool isShared)
        {
            isShared = true;
            if (TemplateValueParsers.TryGetFormat(type, out var format))
            {
                return format(value) ?? throw new InvalidOperationException($"the text format registered for '{type}' returned null");
            }

            if (type.IsEnum)
            {
                return value.ToString();
            }

            isShared = false;
            return value switch
            {
                TimeSpan time => time.ToString("c", CultureInfo.InvariantCulture),
                DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
                DateTimeOffset date => date.ToString("O", CultureInfo.InvariantCulture),
                Guid id => id.ToString("D"),
                Uri uri => uri.OriginalString,
                Version version => version.ToString(),
                _ => null,
            };
        }

        /// <summary>
        /// Converts a saved scalar to a member type: reads the text back, or widens a number whose member has changed
        /// its type since the save.
        /// </summary>
        /// <param name="value">saved text, number or boolean</param>
        /// <param name="type">type to produce, not a nullable</param>
        /// <returns>the converted value</returns>
        public static object Convert(object value, Type type)
        {
            if (type.IsInstanceOfType(value))
            {
                return value;
            }

            if (value is string text && !TemplateValueParsers.TryGetFormat(type, out _))
            {
                if (type.IsEnum)
                {
                    return Enum.Parse(type, text);
                }

                if (TemplateValueConverter.TryParseWellKnown(text, type, out var parsed))
                {
                    return parsed;
                }
            }

            return TemplateValueConverter.Convert(value, type);
        }
    }
}
