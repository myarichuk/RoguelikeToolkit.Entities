namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// Tag in front of every saved value, so that a value can be read, converted or skipped without knowing the member
    /// it was saved from. The numbers are part of the save format: never reuse or renumber them.
    /// </summary>
    internal enum SavedValueKind : byte
    {
        /// <summary>A null reference or an empty nullable.</summary>
        Null = 0,

        /// <summary><see cref="bool"/>, one byte.</summary>
        Boolean = 1,

        /// <summary><see cref="sbyte"/>.</summary>
        SByte = 2,

        /// <summary><see cref="byte"/>.</summary>
        Byte = 3,

        /// <summary><see cref="short"/>.</summary>
        Int16 = 4,

        /// <summary><see cref="ushort"/>.</summary>
        UInt16 = 5,

        /// <summary><see cref="int"/>.</summary>
        Int32 = 6,

        /// <summary><see cref="uint"/>.</summary>
        UInt32 = 7,

        /// <summary><see cref="long"/>.</summary>
        Int64 = 8,

        /// <summary><see cref="ulong"/>.</summary>
        UInt64 = 9,

        /// <summary><see cref="float"/>, raw bits.</summary>
        Single = 10,

        /// <summary><see cref="double"/>, raw bits.</summary>
        Double = 11,

        /// <summary><see cref="decimal"/>, four 32 bit parts.</summary>
        Decimal = 12,

        /// <summary><see cref="char"/>.</summary>
        Char = 13,

        /// <summary>UTF-8 text stored in place, also used for GUIDs, dates and the like.</summary>
        String = 14,

        /// <summary>Index into the text table: enum names and values saved through a registered text format.</summary>
        SharedText = 15,

        /// <summary>Number of an entity, 0 for none.</summary>
        Entity = 16,

        /// <summary>Layout number, then one value per member of the layout.</summary>
        Object = 17,

        /// <summary>Name of an allowed type, then a value of that type.</summary>
        NamedType = 18,

        /// <summary>An object saved earlier: entity number and offset within that entity.</summary>
        Reference = 19,

        /// <summary>Count and items of an array.</summary>
        Array = 20,

        /// <summary>Count and items of a list.</summary>
        List = 21,

        /// <summary>Comparer, count and items of a hash set.</summary>
        Set = 22,

        /// <summary>Comparer, count and key/value pairs of a dictionary.</summary>
        Map = 23,
    }
}
