namespace Test.Shared
{
    using System;
    using System.IO;

    /// <summary>
    /// Non-seekable, read-only stream that produces a deterministic byte pattern of a fixed length without allocating it.
    /// Used to upload and verify large objects without holding them in memory.
    /// </summary>
    internal sealed class S3LitePatternStream : Stream
    {
        private readonly long _Length;
        private long _Position = 0;

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="length">Number of bytes the stream produces.</param>
        internal S3LitePatternStream(long length)
        {
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
            _Length = length;
        }

        public override bool CanRead
        {
            get
            {
                return true;
            }
        }

        public override bool CanSeek
        {
            get
            {
                return false;
            }
        }

        public override bool CanWrite
        {
            get
            {
                return false;
            }
        }

        public override long Length
        {
            get
            {
                throw new NotSupportedException();
            }
        }

        public override long Position
        {
            get
            {
                throw new NotSupportedException();
            }
            set
            {
                throw new NotSupportedException();
            }
        }

        /// <summary>
        /// The byte at a given position of the pattern.
        /// </summary>
        /// <param name="position">Zero-based position.</param>
        /// <returns>Byte.</returns>
        internal static byte ByteAt(long position)
        {
            return (byte)((position * 31 + (position >> 8) + 7) & 0xFF);
        }

        /// <summary>
        /// Fill a buffer with the pattern starting at a given position.
        /// </summary>
        /// <param name="buffer">Buffer.</param>
        /// <param name="offset">Offset in the buffer.</param>
        /// <param name="count">Number of bytes.</param>
        /// <param name="position">Pattern position of the first byte.</param>
        internal static void Fill(byte[] buffer, int offset, int count, long position)
        {
            for (int i = 0; i < count; i++)
            {
                buffer[offset + i] = ByteAt(position + i);
            }
        }

        /// <summary>
        /// Create the pattern as a byte array; only for small lengths.
        /// </summary>
        /// <param name="length">Length.</param>
        /// <returns>Bytes.</returns>
        internal static byte[] ToArray(int length)
        {
            byte[] ret = new byte[length];
            Fill(ret, 0, length, 0);
            return ret;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            long remaining = _Length - _Position;
            if (remaining <= 0) return 0;

            int toRead = remaining < count ? (int)remaining : count;
            Fill(buffer, offset, toRead, _Position);
            _Position += toRead;
            return toRead;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }
}
