namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// State of a saved component. The numbers are part of the save format.
    /// </summary>
    [Flags]
    internal enum ComponentFlags : byte
    {
        /// <summary>An enabled component of the entity's own.</summary>
        None = 0,

        /// <summary>The component is disabled.</summary>
        Disabled = 1,

        /// <summary>The entity shares the world's copy, so no value follows.</summary>
        SharedWithWorld = 2,
    }
}
