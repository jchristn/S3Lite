namespace S3Lite
{
    using System;
    using System.Collections.Specialized;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using RestWrapper;

    /// <summary>
    /// Read-only, forward-only stream over the body of an S3 object, returned by <see cref="ObjectApis.GetStreamAsync"/>.
    /// Data is read directly from the network as you consume it; the object is never buffered in memory.
    /// The stream holds an open HTTP connection: always dispose it (for example with a using statement) when you are done,
    /// even if you did not read to the end.
    /// Not thread safe: read from one thread at a time, as with any network stream.
    /// </summary>
    public sealed class S3ObjectStream : Stream
    {
        #region Public-Members

        /// <summary>
        /// Bucket name.
        /// </summary>
        public string Bucket
        {
            get
            {
                return _Bucket;
            }
        }

        /// <summary>
        /// Object key.
        /// </summary>
        public string Key
        {
            get
            {
                return _Key;
            }
        }

        /// <summary>
        /// Content length reported by the server, or null if the server did not supply one.
        /// </summary>
        public long? ContentLength
        {
            get
            {
                return _ContentLength;
            }
        }

        /// <summary>
        /// Content type reported by the server.
        /// </summary>
        public string? ContentType
        {
            get
            {
                return _ContentType;
            }
        }

        /// <summary>
        /// ETag reported by the server, or null.
        /// </summary>
        public string? ETag
        {
            get
            {
                return _ETag;
            }
        }

        /// <summary>
        /// Last-modified timestamp from the x-amz-meta-s3b-last-modified header, or null if not present.
        /// </summary>
        public DateTime? LastModified
        {
            get
            {
                return _LastModified;
            }
        }

        /// <summary>
        /// Response headers.  Never null.
        /// </summary>
        public NameValueCollection Headers
        {
            get
            {
                return _Headers;
            }
        }

        /// <summary>
        /// Number of bytes read from the stream so far.
        /// </summary>
        public long BytesRead
        {
            get
            {
                return _BytesRead;
            }
        }

        /// <summary>
        /// True until the stream is disposed.
        /// </summary>
        public override bool CanRead
        {
            get
            {
                return !_Disposed;
            }
        }

        /// <summary>
        /// Always false.
        /// </summary>
        public override bool CanSeek
        {
            get
            {
                return false;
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
        /// Content length reported by the server.
        /// </summary>
        /// <exception cref="NotSupportedException">The server did not supply a content length.</exception>
        public override long Length
        {
            get
            {
                if (_ContentLength == null) throw new NotSupportedException("The server did not supply a content length.");
                return _ContentLength.Value;
            }
        }

        /// <summary>
        /// Number of bytes read so far.  Setting the position is not supported.
        /// </summary>
        /// <exception cref="NotSupportedException">Thrown when set.</exception>
        public override long Position
        {
            get
            {
                return _BytesRead;
            }
            set
            {
                throw new NotSupportedException();
            }
        }

        #endregion

        #region Private-Members

        private readonly string _Bucket;
        private readonly string _Key;
        private readonly long? _ContentLength;
        private readonly string? _ContentType;
        private readonly string? _ETag;
        private readonly DateTime? _LastModified;
        private readonly NameValueCollection _Headers;
        private readonly Stream _Inner;
        private RestRequest? _Request;
        private RestResponse? _Response;
        private OperationScope? _Operation;
        private StageScope? _Stage;
        private long _BytesRead = 0;
        private bool _Disposed = false;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.  Takes ownership of the request, response, and telemetry scopes, and disposes them when this stream is disposed.
        /// </summary>
        internal S3ObjectStream(
            string bucket,
            string key,
            RestRequest? request,
            RestResponse response,
            OperationScope? operation,
            StageScope? stage)
        {
            if (response == null) throw new ArgumentNullException(nameof(response));

            _Bucket = bucket;
            _Key = key;
            _Request = request;
            _Response = response;
            _Operation = operation;
            _Stage = stage;
            _Inner = response.Data ?? Stream.Null;
            _ContentLength = response.ContentLength;
            _ContentType = response.ContentType;
            _Headers = response.Headers ?? new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
            _ETag = _Headers.Get(Constants.HeaderETag);

            DateTime lastModified;
            if (Helpers.TryParseLastModified(_Headers, out lastModified)) _LastModified = lastModified;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Read bytes from the object.
        /// </summary>
        /// <param name="buffer">Buffer.</param>
        /// <param name="offset">Offset.</param>
        /// <param name="count">Count.</param>
        /// <returns>Number of bytes read; zero at the end of the object.</returns>
        public override int Read(byte[] buffer, int offset, int count)
        {
            ThrowIfDisposed();

            try
            {
                int read = _Inner.Read(buffer, offset, count);
                _BytesRead += read;
                return read;
            }
            catch (Exception e)
            {
                RecordFailure(e);
                throw;
            }
        }

        /// <summary>
        /// Read bytes from the object asynchronously.
        /// </summary>
        /// <param name="buffer">Buffer.</param>
        /// <param name="offset">Offset.</param>
        /// <param name="count">Count.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Number of bytes read; zero at the end of the object.</returns>
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            ThrowIfDisposed();

            try
            {
                int read = await _Inner.ReadAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false);
                _BytesRead += read;
                return read;
            }
            catch (Exception e)
            {
                RecordFailure(e);
                throw;
            }
        }

#if NETSTANDARD2_1_OR_GREATER || NET
        /// <summary>
        /// Read bytes from the object asynchronously.
        /// </summary>
        /// <param name="buffer">Buffer.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Number of bytes read; zero at the end of the object.</returns>
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();

            try
            {
                int read = await _Inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                _BytesRead += read;
                return read;
            }
            catch (Exception e)
            {
                RecordFailure(e);
                throw;
            }
        }
#endif

        /// <summary>
        /// No-op.
        /// </summary>
        public override void Flush()
        {
        }

        /// <summary>
        /// Not supported.
        /// </summary>
        /// <param name="offset">Offset.</param>
        /// <param name="origin">Origin.</param>
        /// <returns>Nothing; always throws.</returns>
        /// <exception cref="NotSupportedException">Always thrown.</exception>
        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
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
        /// Dispose the stream, releasing the HTTP connection and completing the operation's telemetry.
        /// </summary>
        /// <param name="disposing">Disposing.</param>
        protected override void Dispose(bool disposing)
        {
            if (!_Disposed)
            {
                _Disposed = true;

                if (disposing)
                {
                    _Stage?.Dispose();
                    _Stage = null;

                    _Response?.Dispose();
                    _Response = null;

                    _Request?.Dispose();
                    _Request = null;

                    _Operation?.Dispose();
                    _Operation = null;
                }
            }

            base.Dispose(disposing);
        }

        #endregion

        #region Internal-Methods

        /// <summary>
        /// Record a failure that happened while consuming the stream (for example writing to a destination).
        /// </summary>
        /// <param name="e">Exception.</param>
        internal void Fail(Exception e)
        {
            RecordFailure(e);
        }

        #endregion

        #region Private-Methods

        private void ThrowIfDisposed()
        {
            if (_Disposed) throw new ObjectDisposedException(nameof(S3ObjectStream));
        }

        private void RecordFailure(Exception e)
        {
            _Stage?.Fail(e);
            _Operation?.Fail(e);
        }

        #endregion
    }
}
