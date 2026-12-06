namespace S3Lite
{
    using System;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Read-only view over a caller-supplied stream that exposes exactly a fixed number of bytes, starting at the
    /// stream's current position.  Used for streaming uploads so the HTTP layer always sends a Content-Length
    /// equal to the requested length (S3 rejects chunked transfer encoding for PUT object), even when the source
    /// stream is not seekable or is longer than the requested length.
    /// The underlying stream is never disposed or closed by this type; the caller retains ownership.
    /// </summary>
    internal sealed class BoundedReadStream : Stream
    {
        #region Public-Members

        /// <summary>
        /// Always true.
        /// </summary>
        public override bool CanRead
        {
            get
            {
                return !_Disposed;
            }
        }

        /// <summary>
        /// Reported as true so the HTTP layer can compute the content length.  Repositioning to anywhere other
        /// than the current position requires the underlying stream to be seekable.
        /// </summary>
        public override bool CanSeek
        {
            get
            {
                return !_Disposed;
            }
        }

        /// <summary>
        /// Always false.
        /// </summary>
        public override bool CanWrite
        {
            get
            {
                return false;
            }
        }

        /// <summary>
        /// The number of bytes this stream exposes.
        /// </summary>
        public override long Length
        {
            get
            {
                return _Length;
            }
        }

        /// <summary>
        /// Position relative to the starting position of the underlying stream.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set outside the window.</exception>
        /// <exception cref="NotSupportedException">Thrown when set to a different position on a non-seekable source.</exception>
        public override long Position
        {
            get
            {
                return _Position;
            }
            set
            {
                if (value == _Position) return;
                if (value < 0 || value > _Length) throw new ArgumentOutOfRangeException(nameof(Position));
                if (!_Inner.CanSeek) throw new NotSupportedException("The source stream is not seekable and cannot be repositioned.");
                _Inner.Position = _Origin + value;
                _Position = value;
            }
        }

        #endregion

        #region Private-Members

        private readonly Stream _Inner;
        private readonly long _Length;
        private readonly long _Origin;
        private long _Position = 0;
        private bool _Disposed = false;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="inner">Source stream, read from its current position.</param>
        /// <param name="length">Number of bytes to expose.</param>
        internal BoundedReadStream(Stream inner, long length)
        {
            if (inner == null) throw new ArgumentNullException(nameof(inner));
            if (!inner.CanRead) throw new ArgumentException("The source stream must be readable.", nameof(inner));
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));

            _Inner = inner;
            _Length = length;
            _Origin = inner.CanSeek ? inner.Position : 0;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Read bytes.
        /// </summary>
        /// <param name="buffer">Buffer.</param>
        /// <param name="offset">Offset.</param>
        /// <param name="count">Count.</param>
        /// <returns>Number of bytes read; zero at the end of the exposed range.</returns>
        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateReadArguments(buffer, offset, count);
            int toRead = BytesToRead(count);
            if (toRead == 0) return 0;

            int read = _Inner.Read(buffer, offset, toRead);
            return Advance(read);
        }

        /// <summary>
        /// Read bytes asynchronously.
        /// </summary>
        /// <param name="buffer">Buffer.</param>
        /// <param name="offset">Offset.</param>
        /// <param name="count">Count.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Number of bytes read; zero at the end of the exposed range.</returns>
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ValidateReadArguments(buffer, offset, count);
            int toRead = BytesToRead(count);
            if (toRead == 0) return 0;

            int read = await _Inner.ReadAsync(buffer, offset, toRead, cancellationToken).ConfigureAwait(false);
            return Advance(read);
        }

#if NETSTANDARD2_1_OR_GREATER || NET
        /// <summary>
        /// Read bytes asynchronously.
        /// </summary>
        /// <param name="buffer">Buffer.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Number of bytes read; zero at the end of the exposed range.</returns>
        /// <exception cref="ObjectDisposedException">Thrown when the stream is disposed.</exception>
        /// <exception cref="EndOfStreamException">Thrown when the source ends before the window is filled.</exception>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_Disposed) throw new ObjectDisposedException(nameof(BoundedReadStream));
            int toRead = BytesToRead(buffer.Length);
            if (toRead == 0) return 0;

            int read = await _Inner.ReadAsync(buffer.Slice(0, toRead), cancellationToken).ConfigureAwait(false);
            return Advance(read);
        }
#endif

        /// <summary>
        /// Seek.
        /// </summary>
        /// <param name="offset">Offset.</param>
        /// <param name="origin">Origin.</param>
        /// <returns>New position.</returns>
        public override long Seek(long offset, SeekOrigin origin)
        {
            long target;

            if (origin == SeekOrigin.Begin) target = offset;
            else if (origin == SeekOrigin.Current) target = _Position + offset;
            else target = _Length + offset;

            Position = target;
            return _Position;
        }

        /// <summary>
        /// No-op.
        /// </summary>
        public override void Flush()
        {
        }

        /// <summary>
        /// Not supported.
        /// </summary>
        /// <param name="value">Value.</param>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        /// <summary>
        /// Not supported.
        /// </summary>
        /// <param name="buffer">Buffer.</param>
        /// <param name="offset">Offset.</param>
        /// <param name="count">Count.</param>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        #endregion

        #region Protected-Methods

        /// <summary>
        /// Dispose.  The underlying stream is left open.
        /// </summary>
        /// <param name="disposing">Disposing.</param>
        protected override void Dispose(bool disposing)
        {
            _Disposed = true;
            base.Dispose(disposing);
        }

        #endregion

        #region Private-Methods

        private void ValidateReadArguments(byte[] buffer, int offset, int count)
        {
            if (_Disposed) throw new ObjectDisposedException(nameof(BoundedReadStream));
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            if (buffer.Length - offset < count) throw new ArgumentException("The buffer is too small for the requested offset and count.");
        }

        private int BytesToRead(int requested)
        {
            long remaining = _Length - _Position;
            if (remaining <= 0 || requested <= 0) return 0;
            return remaining < requested ? (int)remaining : requested;
        }

        private int Advance(int read)
        {
            if (read <= 0)
            {
                throw new EndOfStreamException(
                    "The source stream ended after " + _Position.ToString() + " of the " + _Length.ToString() + " bytes specified by contentLength.");
            }

            _Position += read;
            return read;
        }

        #endregion
    }
}
