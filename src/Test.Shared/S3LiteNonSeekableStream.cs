namespace Test.Shared
{
    using System;
    using System.IO;

    /// <summary>
    /// Wraps a stream and hides its seekability, to exercise non-seekable sources.
    /// </summary>
    internal sealed class S3LiteNonSeekableStream : Stream
    {
        private readonly Stream _Inner;

        internal S3LiteNonSeekableStream(Stream inner)
        {
            _Inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public override bool CanRead
        {
            get
            {
                return _Inner.CanRead;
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

        public override int Read(byte[] buffer, int offset, int count)
        {
            return _Inner.Read(buffer, offset, count);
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
