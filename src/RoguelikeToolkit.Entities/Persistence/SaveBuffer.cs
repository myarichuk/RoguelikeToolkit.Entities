using System.Buffers.Binary;
using System.Text;

namespace RoguelikeToolkit.Entities.Persistence
{
    /// <summary>
    /// Growing little-endian byte buffer. Numbers have a fixed width, so that a changed number does not move the
    /// bytes after it.
    /// </summary>
    internal sealed class SaveBuffer
    {
        /// <summary>UTF-8 that refuses broken surrogate pairs instead of replacing them.</summary>
        internal static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        private byte[] _bytes = new byte[4096];

        /// <summary>
        /// Gets the number of bytes written.
        /// </summary>
        public int Length { get; private set; }

        /// <summary>
        /// Gets the written bytes.
        /// </summary>
        public ReadOnlySpan<byte> Written => _bytes.AsSpan(0, Length);

        /// <summary>Copies the written bytes to a stream.</summary>
        /// <param name="stream">destination</param>
        public void CopyTo(Stream stream) => stream.Write(_bytes, 0, Length);

        /// <summary>Appends one byte.</summary>
        /// <param name="value">value to append</param>
        public void WriteByte(byte value) => Reserve(1)[0] = value;

        /// <summary>Appends a 16 bit number.</summary>
        /// <param name="value">value to append</param>
        public void WriteUInt16(ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Reserve(2), value);

        /// <summary>Appends a 32 bit number.</summary>
        /// <param name="value">value to append</param>
        public void WriteInt32(int value) => BinaryPrimitives.WriteInt32LittleEndian(Reserve(4), value);

        /// <summary>Appends a 64 bit number.</summary>
        /// <param name="value">value to append</param>
        public void WriteInt64(long value) => BinaryPrimitives.WriteInt64LittleEndian(Reserve(8), value);

        /// <summary>Appends a length-prefixed UTF-8 string.</summary>
        /// <param name="value">value to append</param>
        public void WriteString(string value)
        {
            var size = Utf8.GetByteCount(value);
            WriteInt32(size);
            Utf8.GetBytes(value, Reserve(size));
        }

        /// <summary>Overwrites a 32 bit number written earlier.</summary>
        /// <param name="position">position of the number</param>
        /// <param name="value">new value</param>
        public void PatchInt32(int position, int value) =>
            BinaryPrimitives.WriteInt32LittleEndian(_bytes.AsSpan(position, 4), value);

        private Span<byte> Reserve(int size)
        {
            var needed = checked(Length + size);
            if (needed > _bytes.Length)
            {
                Array.Resize(ref _bytes, (int)Math.Min(Math.Max(needed, _bytes.Length * 2L), 0x7FFFFFC7));
            }

            var span = _bytes.AsSpan(Length, size);
            Length = needed;
            return span;
        }
    }
}
