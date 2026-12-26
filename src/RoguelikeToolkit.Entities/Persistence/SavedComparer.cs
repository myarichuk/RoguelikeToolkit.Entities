namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// Equality comparer of a saved set or dictionary. The numbers are part of the save format.
    /// </summary>
    internal enum SavedComparer : byte
    {
        /// <summary>The collection's default comparer.</summary>
        Default = 0,

        /// <summary><see cref="StringComparer.Ordinal"/>.</summary>
        Ordinal = 1,

        /// <summary><see cref="StringComparer.OrdinalIgnoreCase"/>.</summary>
        OrdinalIgnoreCase = 2,
    }
}
