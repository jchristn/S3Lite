namespace Test.Shared
{
    using System;
    using System.IO;
    using System.Security.Cryptography;

    /// <summary>
    /// Write-only stream that hashes and counts what is written to it without keeping the data.
    /// </summary>
    internal sealed class S3LiteHashingWriteStream : Stream
    {
        private readonly IncrementalHash _Hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private long _Written = 0;
        private string? _Sha256 = null;

        /// <summary>
        /// Number of bytes written.
        /// </summary>
        internal long Written
        {
            get
            {
                return _Written;
            }
        }

        /// <summary>
        /// Lowercase hex SHA-256 of everything written.  Finalizes the hash on first access.
        /// </summary>
        internal string Sha256
        {
            get
            {
                if (_Sha256 == null) _Sha256 = Convert.ToHexString(_Hash.GetHashAndReset()).ToLowerInvariant();
                return _Sha256;
            }
        }

        public override bool CanRead
        {
            get
            {
                return false;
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
                return true;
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

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_Sha256 != null) throw new InvalidOperationException("The hash has already been finalized.");
            _Hash.AppendData(buffer, offset, count);
            _Written += count;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _Hash.Dispose();
            base.Dispose(disposing);
        }
    }
}
