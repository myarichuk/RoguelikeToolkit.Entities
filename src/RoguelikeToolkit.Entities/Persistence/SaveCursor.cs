using System.Buffers.Binary;
using System.Text;

namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// Bounds-checked reader over a buffered save.
    /// </summary>
    internal sealed class SaveCursor
    {
        private readonly byte[] _bytes;

        /// <summary>
        /// Initializes a new instance of the <see cref="SaveCursor"/> class.
        /// </summary>
        /// <param name="bytes">save body</param>
        public SaveCursor(byte[] bytes) => _bytes = bytes;

        /// <summary>
        /// Gets the current position.
        /// </summary>
        public int Position { get; private set; }

        /// <summary>
        /// Gets the number of bytes left.
        /// </summary>
        public int Remaining => _bytes.Length - Position;

        /// <summary>Moves to another position.</summary>
        /// <param name="position">position from the start of the body</param>
        public void Seek(int position) =>
            Position = position >= 0 && position <= _bytes.Length ? position : throw Truncated();

        /// <summary>Skips bytes.</summary>
        /// <param name="size">number of bytes</param>
        public void Skip(int size) => Take(size);

        /// <summary>Reads one byte.</summary>
        /// <returns>the value</returns>
        public byte ReadByte() => Take(1)[0];

        /// <summary>Reads a 16 bit number.</summary>
        /// <returns>the value</returns>
        public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));

        /// <summary>Reads a 32 bit number.</summary>
        /// <returns>the value</returns>
        public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));

        /// <summary>Reads a 64 bit number.</summary>
        /// <returns>the value</returns>
        public long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian(Take(8));

        /// <summary>Reads a length-prefixed UTF-8 string.</summary>
        /// <returns>the value</returns>
        public string ReadString()
        {
            try
            {
                return SaveBuffer.Utf8.GetString(Take(ReadInt32()));
            }
            catch (DecoderFallbackException e)
            {
                throw new InvalidDataException("The entity save is damaged: it holds a text that is not UTF-8.", e);
            }
        }

        /// <summary>
        /// Reads a number of items, refusing more than the rest of the save can hold.
        /// </summary>
        /// <param name="minimumItemSize">smallest size of one item in bytes</param>
        /// <returns>the count</returns>
        public int ReadCount(int minimumItemSize)
        {
            var count = ReadInt32();
            return count >= 0 && count <= Remaining / minimumItemSize
                ? count
                : throw new InvalidDataException($"The entity save is damaged: impossible item count {count}.");
        }

        private static InvalidDataException Truncated() => new("The entity save is damaged: it ends in the middle of a value.");

        private ReadOnlySpan<byte> Take(int size)
        {
            if (size < 0 || size > Remaining)
            {
                throw Truncated();
            }

            var span = _bytes.AsSpan(Position, size);
            Position += size;
            return span;
        }
    }
}
