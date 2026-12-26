namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// CRC-32 (IEEE 802.3), to tell a damaged save from a readable one. The BCL has none on all target frameworks.
    /// </summary>
    internal static class Crc32
    {
        private static readonly uint[] Table = BuildTable();

        /// <summary>
        /// Computes the checksum of <paramref name="data"/>.
        /// </summary>
        /// <param name="data">bytes to check</param>
        /// <returns>the checksum</returns>
        public static uint Compute(ReadOnlySpan<byte> data)
        {
            var crc = uint.MaxValue;
            foreach (var value in data)
            {
                crc = Table[(byte)(crc ^ value)] ^ (crc >> 8);
            }

            return ~crc;
        }

        private static uint[] BuildTable()
        {
            var table = new uint[256];
            for (var i = 0u; i < table.Length; i++)
            {
                var entry = i;
                for (var bit = 0; bit < 8; bit++)
                {
                    entry = (entry & 1) != 0 ? 0xEDB88320u ^ (entry >> 1) : entry >> 1;
                }

                table[i] = entry;
            }

            return table;
        }
    }
}
