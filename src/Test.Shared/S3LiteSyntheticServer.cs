namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite.ApiObjects;

    /// <summary>
    /// In-process S3-compatible HTTP server for tests.  Requests are handled one at a time, in arrival order.
    /// Owns the listener lifecycle and request dispatch; state, handlers, and validation live in their own classes.
    /// </summary>
    internal sealed class S3LiteSyntheticServer : IDisposable, IAsyncDisposable
    {
        private readonly CancellationTokenSource _CancellationTokenSource = new CancellationTokenSource();
        private readonly string _Hostname = "127.0.0.1";
        private readonly HttpListener _Listener;
        private readonly int _Port;
        private readonly string _Region = "us-test-1";
        private readonly S3LiteSyntheticStore _Store;
        private readonly S3LiteSyntheticResponder _Responder = new S3LiteSyntheticResponder();
        private readonly S3LiteSyntheticRequestLog _Log = new S3LiteSyntheticRequestLog();
        private readonly S3LiteSyntheticServiceHandler _ServiceHandler;
        private readonly S3LiteSyntheticBucketHandler _BucketHandler;
        private readonly S3LiteSyntheticObjectHandler _ObjectHandler;
        private readonly S3LiteSyntheticMultipartStore _Multipart = new S3LiteSyntheticMultipartStore();
        private readonly S3LiteSyntheticMultipartHandler _MultipartHandler;
        private readonly HashSet<Task> _InFlight = new HashSet<Task>();
        private readonly object _InFlightLock = new object();
        private int _Disposed = 0;
        private int _ChunkedResponsesSent = 0;
        private Task _ListenerTask = Task.CompletedTask;

        /// <summary>
        /// Access key accepted when signature validation is enabled.
        /// </summary>
        internal const string AccessKey = "synthetic-access-key";

        /// <summary>
        /// Secret key used to validate SigV4 signatures.
        /// </summary>
        internal const string SecretKey = "synthetic-secret-key";

        /// <summary>
        /// When true, every request carrying an Authorization header is validated the way S3 does: the SigV4
        /// signature is recomputed from the received request, and for signed payloads the body hash is checked
        /// against x-amz-content-sha256.  Failures return 403 SignatureDoesNotMatch (or 400 BadDigest).
        /// </summary>
        internal bool ValidateSignatures { get; set; } = false;

        /// <summary>
        /// When true, response bodies are sent with HTTP 'Transfer-Encoding: chunked' instead of Content-Length.
        /// HEAD responses and responses without a body keep Content-Length.  Defaults to the value of
        /// <see cref="S3LiteSyntheticChunkedScope.Enabled"/> when the server is started.
        /// </summary>
        internal bool ChunkedResponses { get; set; } = false;

        /// <summary>
        /// Number of responses sent with 'Transfer-Encoding: chunked'.
        /// </summary>
        internal int ChunkedResponsesSent
        {
            get
            {
                return Volatile.Read(ref _ChunkedResponsesSent);
            }
        }

        /// <summary>
        /// Number of requests whose signature was validated successfully.
        /// </summary>
        internal int SignaturesValidated
        {
            get
            {
                return _Log.SignaturesValidated;
            }
        }

        /// <summary>
        /// Reason the most recent signature validation failed, or null.
        /// </summary>
        internal string? LastSignatureFailure
        {
            get
            {
                return _Log.SignatureFailure;
            }
        }

        /// <summary>
        /// Content-Length of the most recent request, or -1 when it was absent (for example chunked transfer encoding).
        /// </summary>
        internal long LastRequestContentLength
        {
            get
            {
                return _Log.ContentLength;
            }
        }

        /// <summary>
        /// True if the most recent request used chunked transfer encoding.
        /// </summary>
        internal bool LastRequestChunked
        {
            get
            {
                return _Log.Chunked;
            }
        }

        /// <summary>
        /// Number of bytes received by the most recent upload to a sink bucket, or -1.
        /// </summary>
        internal long LastSinkLength
        {
            get
            {
                return _Log.SinkLength;
            }
        }

        /// <summary>
        /// Lowercase hex SHA-256 of the most recent upload to a sink bucket, or null.
        /// </summary>
        internal string? LastSinkSha256
        {
            get
            {
                return _Log.SinkSha256;
            }
        }

        /// <summary>
        /// Multipart state: fault injection and observations for tests.
        /// </summary>
        internal S3LiteSyntheticMultipartStore Multipart
        {
            get
            {
                return _Multipart;
            }
        }

        /// <summary>
        /// Base URL, for example http://127.0.0.1:12345.
        /// </summary>
        internal string BaseUrl
        {
            get
            {
                return "http://" + _Hostname + ":" + _Port.ToString();
            }
        }

        /// <summary>
        /// Hostname.
        /// </summary>
        internal string Hostname
        {
            get
            {
                return _Hostname;
            }
        }

        /// <summary>
        /// Port.
        /// </summary>
        internal int Port
        {
            get
            {
                return _Port;
            }
        }

        /// <summary>
        /// Default region.
        /// </summary>
        internal string Region
        {
            get
            {
                return _Region;
            }
        }

        /// <summary>
        /// Host header value presented on the most recently handled request.
        /// </summary>
        internal string? LastHostHeader
        {
            get
            {
                return _Log.HostHeader;
            }
        }

        /// <summary>
        /// HTTP method of the most recently handled request.
        /// </summary>
        internal string? LastHttpMethod
        {
            get
            {
                return _Log.HttpMethod;
            }
        }

        /// <summary>
        /// Raw (still percent-encoded) path and query of the most recently handled request.
        /// </summary>
        internal string? LastRawPathAndQuery
        {
            get
            {
                return _Log.RawPathAndQuery;
            }
        }

        /// <summary>
        /// Headers presented on the most recently handled request.
        /// </summary>
        internal NameValueCollection? LastRequestHeaders
        {
            get
            {
                return _Log.Headers;
            }
        }

        private S3LiteSyntheticServer(int port)
        {
            _Port = port;
            _Listener = new HttpListener();
            _Listener.Prefixes.Add("http://" + _Hostname + ":" + _Port.ToString() + "/");
            _Store = new S3LiteSyntheticStore(_Region);
            _ServiceHandler = new S3LiteSyntheticServiceHandler(_Store, _Responder);
            _BucketHandler = new S3LiteSyntheticBucketHandler(_Store, _Responder);
            _ObjectHandler = new S3LiteSyntheticObjectHandler(_Store, _Responder, _Log);
            _MultipartHandler = new S3LiteSyntheticMultipartHandler(_Store, _Multipart, _Responder, _Log);
        }

        /// <summary>
        /// Start a server on a free loopback port.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Running server.</returns>
        internal static async Task<S3LiteSyntheticServer> StartAsync(CancellationToken cancellationToken = default)
        {
            int port = GetAvailablePort();
            S3LiteSyntheticServer server = new S3LiteSyntheticServer(port);
            server.ChunkedResponses = S3LiteSyntheticChunkedScope.Enabled;
            server._Listener.Start();
            server._ListenerTask = server.ListenAsync(server._CancellationTokenSource.Token);
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            return server;
        }

        internal bool BucketExists(string bucketName) => _Store.BucketExists(bucketName);

        internal HttpClient CreateHttpClient(TimeSpan? timeout = null)
        {
            HttpClient client = new HttpClient();
            if (timeout != null) client.Timeout = timeout.Value;
            return client;
        }

        internal byte[] GetObjectData(string bucketName, string key) => (byte[])_Store.GetObject(bucketName, key).Data.Clone();

        internal string GetObjectContentType(string bucketName, string key) => _Store.GetObject(bucketName, key).ContentType;

        internal string GetBucketRegion(string bucketName) => _Store.GetBucketRegion(bucketName);

        internal bool ObjectExists(string bucketName, string key) => _Store.ObjectExists(bucketName, key);

        /// <summary>
        /// Add a response header value emitted on object GET and HEAD responses.
        /// Adding the same name more than once emits the header repeatedly.
        /// </summary>
        internal void AddRepeatedObjectResponseHeader(string name, string value) => _Store.AddRepeatedObjectResponseHeader(name, value);

        /// <summary>
        /// Seed an object whose content is the <see cref="S3LitePatternStream"/> pattern of the given length.
        /// The content is generated while responding and never held in memory.  The bucket must exist.
        /// </summary>
        internal void SeedGeneratedObject(string bucketName, string key, long length) => _Store.SeedGeneratedObject(bucketName, key, length);

        /// <summary>
        /// Seed a bucket whose object uploads are hashed and counted while streaming, then discarded.
        /// See <see cref="LastSinkLength"/> and <see cref="LastSinkSha256"/>.
        /// </summary>
        internal void SeedSinkBucket(string bucketName) => _Store.SeedSinkBucket(bucketName);

        internal void SeedBucket(string bucketName, string? region = null) => _Store.SeedBucket(bucketName, region);

        internal void SeedObject(string bucketName, string key, byte[]? data, string? contentType = "application/octet-stream") => _Store.SeedObject(bucketName, key, data, contentType);

        /// <summary>
        /// Stop the server.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _Disposed, 1) != 0) return;
            StopListener();

            try
            {
                _ListenerTask.GetAwaiter().GetResult();
                Task.WhenAll(SnapshotInFlight()).GetAwaiter().GetResult();
            }
            catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException || e is TaskCanceledException)
            {
            }

            ReleaseResources();
        }

        /// <summary>
        /// Stop the server.
        /// </summary>
        /// <returns>Task.</returns>
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _Disposed, 1) != 0) return;
            StopListener();

            try
            {
                await _ListenerTask.ConfigureAwait(false);
                await Task.WhenAll(SnapshotInFlight()).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException || e is TaskCanceledException)
            {
            }

            ReleaseResources();
        }

        private void StopListener()
        {
            _CancellationTokenSource.Cancel();

            try
            {
                _Listener.Stop();
            }
            catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException)
            {
            }

            _Listener.Close();
        }

        private void ReleaseResources()
        {
            _CancellationTokenSource.Dispose();
            _Store.Dispose();
            _Multipart.Dispose();
        }

        private static int GetAvailablePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private async Task ListenAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                HttpListenerContext context;

                try
                {
                    context = await _Listener.GetContextAsync().ConfigureAwait(false);
                }
                catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException)
                {
                    break;
                }

                // Requests are handled concurrently, as a real server would, so concurrent part uploads can be observed.
                _ = TrackAsync(context, cancellationToken);
            }
        }

        private async Task TrackAsync(HttpListenerContext context, CancellationToken cancellationToken)
        {
            Task handling = HandleContextAsync(context, cancellationToken);
            lock (_InFlightLock) _InFlight.Add(handling);

            try
            {
                await handling.ConfigureAwait(false);
            }
            finally
            {
                lock (_InFlightLock) _InFlight.Remove(handling);
            }
        }

        private List<Task> SnapshotInFlight()
        {
            lock (_InFlightLock)
            {
                return _InFlight.ToList();
            }
        }

        private async Task HandleContextAsync(HttpListenerContext context, CancellationToken cancellationToken)
        {
            // Response writers send Content-Length unless chunked transfer encoding was selected here.
            if (ChunkedResponses) context.Response.SendChunked = true;

            try
            {
                S3LiteSyntheticRequest request = new S3LiteSyntheticRequest(context);
                _Log.RecordRequest(request);

                if (ValidateSignatures && request.HasAuthorization)
                {
                    string? failure = await S3LiteSyntheticSignatureValidator.ValidateAsync(request, AccessKey, SecretKey, cancellationToken).ConfigureAwait(false);
                    _Log.SignatureFailure = failure;

                    if (failure != null)
                    {
                        ErrorCode code = failure.StartsWith("BadDigest", StringComparison.Ordinal) ? ErrorCode.BadDigest : ErrorCode.SignatureDoesNotMatch;
                        await _Responder.SendErrorAsync(context.Response, code, request.AbsolutePath).ConfigureAwait(false);
                        return;
                    }

                    _Log.RecordSignatureValidated();
                }

                await DispatchAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                try
                {
                    byte[] payload = Encoding.UTF8.GetBytes("Synthetic server error: " + exception.Message);
                    await S3LiteSyntheticResponder.WriteAsync(context.Response, 500, "text/plain", payload, true, null).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // The client may already have gone away (for example an aborted streaming upload or download).
                }
            }
            finally
            {
                try
                {
                    if (context.Response.SendChunked) Interlocked.Increment(ref _ChunkedResponsesSent);
                    context.Response.Close();
                }
                catch (Exception e) when (e is HttpListenerException || e is ObjectDisposedException)
                {
                }
            }
        }

        private async Task DispatchAsync(S3LiteSyntheticRequest request, CancellationToken cancellationToken)
        {
            if (String.Equals(request.AbsolutePath, "/", StringComparison.Ordinal))
            {
                await _ServiceHandler.HandleAsync(request).ConfigureAwait(false);
                return;
            }

            if (request.BucketName == null)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.InvalidURI, request.AbsolutePath).ConfigureAwait(false);
                return;
            }

            if (await _MultipartHandler.TryHandleAsync(request, cancellationToken).ConfigureAwait(false)) return;

            bool handled = String.IsNullOrEmpty(request.Key)
                ? await _BucketHandler.TryHandleAsync(request, cancellationToken).ConfigureAwait(false)
                : await _ObjectHandler.TryHandleAsync(request, cancellationToken).ConfigureAwait(false);

            if (!handled)
                await _Responder.SendErrorAsync(request.Response, ErrorCode.MethodNotAllowed, request.AbsolutePath, request.Key).ConfigureAwait(false);
        }
    }
}
