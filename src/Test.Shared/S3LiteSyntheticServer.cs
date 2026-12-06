namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Net.Sockets;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using AWSSignatureGenerator;
    using S3Lite;
    using S3Lite.ApiObjects;

    internal sealed class S3LiteSyntheticServer : IDisposable, IAsyncDisposable
    {
        private readonly Dictionary<string, S3LiteSyntheticBucket> _Buckets = new Dictionary<string, S3LiteSyntheticBucket>(StringComparer.Ordinal);
        private readonly ReaderWriterLockSlim _BucketsLock = new ReaderWriterLockSlim();
        private readonly CancellationTokenSource _CancellationTokenSource = new CancellationTokenSource();
        private readonly string _Hostname = "127.0.0.1";
        private readonly HttpListener _Listener;
        private readonly Owner _Owner = new Owner("synthetic-owner-id", "synthetic-owner");
        private readonly int _Port;
        private readonly string _Region = "us-test-1";
        private readonly SerializationHelper _Serializer = new SerializationHelper();
        private int _Disposed = 0;
        private Task _ListenerTask = Task.CompletedTask;
        private string? _LastHostHeader = null;
        private string? _LastHttpMethod = null;
        private string? _LastRawPathAndQuery = null;
        private NameValueCollection? _LastRequestHeaders = null;
        private readonly NameValueCollection _RepeatedObjectResponseHeaders = new NameValueCollection(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, long> _GeneratedObjects = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly HashSet<string> _SinkBuckets = new HashSet<string>(StringComparer.Ordinal);
        private byte[]? _CurrentBody = null;
        private long _LastRequestContentLength = -1;
        private bool _LastRequestChunked = false;
        private long _LastSinkLength = -1;
        private string? _LastSinkSha256 = null;
        private string? _LastSignatureFailure = null;
        private int _SignaturesValidated = 0;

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
        /// Number of requests whose signature was validated successfully.
        /// </summary>
        internal int SignaturesValidated
        {
            get
            {
                return _SignaturesValidated;
            }
        }

        /// <summary>
        /// Reason the most recent signature validation failed, or null.
        /// </summary>
        internal string? LastSignatureFailure
        {
            get
            {
                return _LastSignatureFailure;
            }
        }

        /// <summary>
        /// Content-Length of the most recent request, or -1 when it was absent (for example chunked transfer encoding).
        /// </summary>
        internal long LastRequestContentLength
        {
            get
            {
                return _LastRequestContentLength;
            }
        }

        /// <summary>
        /// True if the most recent request used chunked transfer encoding.
        /// </summary>
        internal bool LastRequestChunked
        {
            get
            {
                return _LastRequestChunked;
            }
        }

        /// <summary>
        /// Number of bytes received by the most recent upload to a sink bucket, or -1.
        /// </summary>
        internal long LastSinkLength
        {
            get
            {
                return _LastSinkLength;
            }
        }

        /// <summary>
        /// Lowercase hex SHA-256 of the most recent upload to a sink bucket, or null.
        /// </summary>
        internal string? LastSinkSha256
        {
            get
            {
                return _LastSinkSha256;
            }
        }

        private S3LiteSyntheticServer(int port)
        {
            _Port = port;
            _Listener = new HttpListener();
            _Listener.Prefixes.Add("http://" + _Hostname + ":" + _Port.ToString() + "/");
        }

        internal string BaseUrl
        {
            get
            {
                return "http://" + _Hostname + ":" + _Port.ToString();
            }
        }

        internal string Hostname
        {
            get
            {
                return _Hostname;
            }
        }

        internal int Port
        {
            get
            {
                return _Port;
            }
        }

        internal string Region
        {
            get
            {
                return _Region;
            }
        }

        /// <summary>
        /// Host header value presented on the most recently handled request.
        /// Used to verify the Host header a gateway-routed request carries.
        /// </summary>
        internal string? LastHostHeader
        {
            get
            {
                return _LastHostHeader;
            }
        }

        /// <summary>
        /// HTTP method of the most recently handled request.
        /// </summary>
        internal string? LastHttpMethod
        {
            get
            {
                return _LastHttpMethod;
            }
        }

        /// <summary>
        /// Raw (still percent-encoded) path and query of the most recently handled request.
        /// Used to reconstruct the upstream URL a gateway-routed request was signed against.
        /// </summary>
        internal string? LastRawPathAndQuery
        {
            get
            {
                return _LastRawPathAndQuery;
            }
        }

        /// <summary>
        /// Headers presented on the most recently handled request.
        /// Used to recompute the SigV4 signature a gateway-routed request carries.
        /// </summary>
        internal NameValueCollection? LastRequestHeaders
        {
            get
            {
                return _LastRequestHeaders;
            }
        }

        internal static async Task<S3LiteSyntheticServer> StartAsync(CancellationToken cancellationToken = default)
        {
            int port = GetAvailablePort();
            S3LiteSyntheticServer server = new S3LiteSyntheticServer(port);
            server._Listener.Start();
            server._ListenerTask = server.ListenAsync(server._CancellationTokenSource.Token);
            await Task.Delay(50, cancellationToken).ConfigureAwait(false);
            return server;
        }

        internal bool BucketExists(string bucketName)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));

            _BucketsLock.EnterReadLock();
            try
            {
                return _Buckets.ContainsKey(bucketName);
            }
            finally
            {
                _BucketsLock.ExitReadLock();
            }
        }

        internal HttpClient CreateHttpClient(TimeSpan? timeout = null)
        {
            HttpClient client = new HttpClient();
            if (timeout != null) client.Timeout = timeout.Value;
            return client;
        }

        internal byte[] GetObjectData(string bucketName, string key)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            if (String.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));

            _BucketsLock.EnterReadLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                    throw new InvalidOperationException("Bucket '" + bucketName + "' does not exist.");

                if (!bucket.Objects.TryGetValue(key, out S3LiteSyntheticObject? obj) || obj == null)
                    throw new InvalidOperationException("Object '" + key + "' does not exist in bucket '" + bucketName + "'.");

                return (byte[])obj.Data.Clone();
            }
            finally
            {
                _BucketsLock.ExitReadLock();
            }
        }

        internal string GetObjectContentType(string bucketName, string key)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            if (String.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));

            _BucketsLock.EnterReadLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                    throw new InvalidOperationException("Bucket '" + bucketName + "' does not exist.");

                if (!bucket.Objects.TryGetValue(key, out S3LiteSyntheticObject? obj) || obj == null)
                    throw new InvalidOperationException("Object '" + key + "' does not exist in bucket '" + bucketName + "'.");

                return obj.ContentType;
            }
            finally
            {
                _BucketsLock.ExitReadLock();
            }
        }

        internal string GetBucketRegion(string bucketName)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));

            _BucketsLock.EnterReadLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                    throw new InvalidOperationException("Bucket '" + bucketName + "' does not exist.");

                return bucket.Region;
            }
            finally
            {
                _BucketsLock.ExitReadLock();
            }
        }

        internal bool ObjectExists(string bucketName, string key)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            if (String.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));

            _BucketsLock.EnterReadLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null) return false;
                return bucket.Objects.ContainsKey(key);
            }
            finally
            {
                _BucketsLock.ExitReadLock();
            }
        }

        /// <summary>
        /// Add a response header value emitted on object GET and HEAD responses.
        /// Adding the same name more than once emits the header repeatedly.
        /// </summary>
        internal void AddRepeatedObjectResponseHeader(string name, string value)
        {
            if (String.IsNullOrWhiteSpace(name)) throw new ArgumentNullException(nameof(name));
            if (value == null) throw new ArgumentNullException(nameof(value));

            lock (_RepeatedObjectResponseHeaders)
            {
                _RepeatedObjectResponseHeaders.Add(name, value);
            }
        }

        /// <summary>
        /// Seed an object whose content is the <see cref="S3LitePatternStream"/> pattern of the given length.
        /// The content is generated while responding and never held in memory.  The bucket must exist.
        /// </summary>
        internal void SeedGeneratedObject(string bucketName, string key, long length)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            if (String.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
            if (!BucketExists(bucketName)) throw new InvalidOperationException("Bucket '" + bucketName + "' does not exist.");

            lock (_GeneratedObjects)
            {
                _GeneratedObjects[bucketName + "/" + key] = length;
            }
        }

        /// <summary>
        /// Seed a bucket whose object uploads are hashed and counted while streaming, then discarded.
        /// See <see cref="LastSinkLength"/> and <see cref="LastSinkSha256"/>.
        /// </summary>
        internal void SeedSinkBucket(string bucketName)
        {
            SeedBucket(bucketName);

            lock (_SinkBuckets)
            {
                _SinkBuckets.Add(bucketName);
            }
        }

        internal void SeedBucket(string bucketName, string? region = null)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            string targetRegion = String.IsNullOrWhiteSpace(region) ? _Region : region;

            _BucketsLock.EnterWriteLock();
            try
            {
                if (_Buckets.ContainsKey(bucketName))
                    throw new InvalidOperationException("Bucket '" + bucketName + "' is already seeded.");

                _Buckets.Add(bucketName, new S3LiteSyntheticBucket(bucketName, targetRegion));
            }
            finally
            {
                _BucketsLock.ExitWriteLock();
            }
        }

        internal void SeedObject(string bucketName, string key, byte[]? data, string? contentType = "application/octet-stream")
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            if (String.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));

            _BucketsLock.EnterWriteLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                    throw new InvalidOperationException("Bucket '" + bucketName + "' does not exist.");

                bucket.Objects[key] = new S3LiteSyntheticObject(key, data, contentType);
            }
            finally
            {
                _BucketsLock.ExitWriteLock();
            }
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        public async ValueTask DisposeAsync()
        {
            await DisposeAsyncCore().ConfigureAwait(false);
            Dispose(false);
            GC.SuppressFinalize(this);
        }

        private void Dispose(bool disposing)
        {
            if (!disposing) return;
            if (Interlocked.Exchange(ref _Disposed, 1) != 0) return;

            _CancellationTokenSource.Cancel();

            try
            {
                _Listener.Stop();
            }
            catch (HttpListenerException)
            {
            }
            catch (ObjectDisposedException)
            {
            }

            _Listener.Close();

            try
            {
                _ListenerTask.GetAwaiter().GetResult();
            }
            catch (HttpListenerException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (TaskCanceledException)
            {
            }

            _CancellationTokenSource.Dispose();
            _BucketsLock.Dispose();
        }

        private static int GetAvailablePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private static Dictionary<string, string> ParseQueryString(string query)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (String.IsNullOrEmpty(query)) return values;

            string trimmed = query.StartsWith("?", StringComparison.Ordinal) ? query.Substring(1) : query;
            if (String.IsNullOrEmpty(trimmed)) return values;

            string[] pairs = trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries);

            foreach (string pair in pairs)
            {
                int separatorIndex = pair.IndexOf('=');
                if (separatorIndex >= 0)
                {
                    string key = Uri.UnescapeDataString(pair.Substring(0, separatorIndex));
                    string value = Uri.UnescapeDataString(pair.Substring(separatorIndex + 1));
                    values[key] = value;
                }
                else
                {
                    string key = Uri.UnescapeDataString(pair);
                    values[key] = String.Empty;
                }
            }

            return values;
        }

        private async ValueTask DisposeAsyncCore()
        {
            if (Interlocked.Exchange(ref _Disposed, 1) != 0) return;

            _CancellationTokenSource.Cancel();

            try
            {
                _Listener.Stop();
            }
            catch (HttpListenerException)
            {
            }
            catch (ObjectDisposedException)
            {
            }

            _Listener.Close();

            try
            {
                await _ListenerTask.ConfigureAwait(false);
            }
            catch (HttpListenerException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (TaskCanceledException)
            {
            }

            _CancellationTokenSource.Dispose();
            _BucketsLock.Dispose();
        }

        private async Task HandleBucketDeleteAsync(HttpListenerContext context, string bucketName)
        {
            if (!RequestHasAuthorization(context.Request))
            {
                await SendErrorAsync(context.Response, ErrorCode.AccessDenied, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            bool bucketMissing = false;
            bool bucketNotEmpty = false;

            _BucketsLock.EnterWriteLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                {
                    bucketMissing = true;
                }
                else if (bucket.Objects.Count > 0)
                {
                    bucketNotEmpty = true;
                }
                else
                {
                    _Buckets.Remove(bucketName);
                }
            }
            finally
            {
                _BucketsLock.ExitWriteLock();
            }

            if (bucketMissing)
            {
                await SendErrorAsync(context.Response, ErrorCode.NoSuchBucket, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            if (bucketNotEmpty)
            {
                await SendErrorAsync(context.Response, ErrorCode.BucketNotEmpty, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            await WriteResponseAsync(context.Response, 204, "application/xml", Array.Empty<byte>(), false, null).ConfigureAwait(false);
        }

        private async Task HandleBucketExistsAsync(HttpListenerContext context, string bucketName)
        {
            bool exists = BucketExists(bucketName);

            if (exists)
            {
                await WriteResponseAsync(context.Response, 200, "application/xml", Array.Empty<byte>(), false, null).ConfigureAwait(false);
            }
            else
            {
                await SendErrorAsync(context.Response, ErrorCode.NoSuchBucket, "/" + bucketName, sendBody: false).ConfigureAwait(false);
            }
        }

        private async Task HandleBucketListAsync(HttpListenerContext context, string bucketName, Dictionary<string, string> query)
        {
            bool bucketMissing = false;
            ListBucketResult? result = null;
            Dictionary<string, string>? headers = null;

            _BucketsLock.EnterReadLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                {
                    bucketMissing = true;
                }
                else
                {
                    string? prefix = query.ContainsKey("prefix") ? query["prefix"] : null;
                    string? marker = query.ContainsKey("marker") ? query["marker"] : null;
                    int maxKeys = query.ContainsKey("max-keys") && Int32.TryParse(query["max-keys"], out int parsedMaxKeys) ? parsedMaxKeys : 1000;
                    int startIndex = 0;

                    if (query.ContainsKey("continuation-token"))
                    {
                        Int32.TryParse(query["continuation-token"], out startIndex);
                    }
                    else if (!String.IsNullOrEmpty(marker))
                    {
                        List<string> markerOrderedKeys = bucket.Objects.Keys.OrderBy(key => key, StringComparer.Ordinal).ToList();
                        int markerIndex = markerOrderedKeys.FindIndex(key => String.Equals(key, marker, StringComparison.Ordinal));
                        if (markerIndex >= 0) startIndex = markerIndex + 1;
                    }

                    List<S3LiteSyntheticObject> filteredObjects = bucket.Objects.Values
                        .Where(obj => String.IsNullOrEmpty(prefix) || obj.Key.StartsWith(prefix, StringComparison.Ordinal))
                        .OrderBy(obj => obj.Key, StringComparer.Ordinal)
                        .ToList();

                    List<S3LiteSyntheticObject> page = filteredObjects
                        .Skip(startIndex)
                        .Take(maxKeys)
                        .ToList();

                    bool isTruncated = (startIndex + page.Count) < filteredObjects.Count;
                    string? nextToken = isTruncated ? (startIndex + page.Count).ToString() : null;

                    List<ObjectMetadata> metadata = new List<ObjectMetadata>();

                    foreach (S3LiteSyntheticObject obj in page)
                    {
                        metadata.Add(new ObjectMetadata(obj.Key, obj.LastModifiedUtc, obj.ETag, obj.Data.LongLength, _Owner));
                    }

                    result = new ListBucketResult(
                        bucket.Name,
                        metadata,
                        metadata.Count,
                        maxKeys,
                        prefix,
                        marker,
                        null,
                        isTruncated,
                        nextToken,
                        null,
                        bucket.Region);

                    headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    headers["x-amz-bucket-region"] = bucket.Region;
                }
            }
            finally
            {
                _BucketsLock.ExitReadLock();
            }

            if (bucketMissing)
            {
                await SendErrorAsync(context.Response, ErrorCode.NoSuchBucket, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            await SendXmlAsync(
                context.Response,
                200,
                result ?? throw new InvalidOperationException("Bucket listing payload was not populated."),
                headers).ConfigureAwait(false);
        }

        private async Task HandleBucketWriteAsync(HttpListenerContext context, string bucketName, CancellationToken cancellationToken)
        {
            if (!RequestHasAuthorization(context.Request))
            {
                await SendErrorAsync(context.Response, ErrorCode.AccessDenied, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            string region = _Region;
            bool bucketAlreadyExists = false;
            byte[] requestBody = await ReadRequestBodyAsync(context.Request, cancellationToken).ConfigureAwait(false);

            if (requestBody.Length > 0)
            {
                try
                {
                    CreateBucketConfiguration configuration = _Serializer.DeserializeXml<CreateBucketConfiguration>(requestBody);
                    if (configuration != null && !String.IsNullOrWhiteSpace(configuration.LocationConstraint))
                        region = configuration.LocationConstraint;
                }
                catch (Exception)
                {
                    await SendErrorAsync(context.Response, ErrorCode.MalformedXML, "/" + bucketName).ConfigureAwait(false);
                    return;
                }
            }

            _BucketsLock.EnterWriteLock();
            try
            {
                if (_Buckets.ContainsKey(bucketName))
                {
                    bucketAlreadyExists = true;
                }
                else
                {
                    _Buckets.Add(bucketName, new S3LiteSyntheticBucket(bucketName, region));
                }
            }
            finally
            {
                _BucketsLock.ExitWriteLock();
            }

            if (bucketAlreadyExists)
            {
                await SendErrorAsync(context.Response, ErrorCode.BucketAlreadyOwnedByYou, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            await WriteResponseAsync(context.Response, 200, "application/xml", Array.Empty<byte>(), true, null).ConfigureAwait(false);
        }

        private async Task HandleContextAsync(HttpListenerContext context, CancellationToken cancellationToken)
        {
            try
            {
                _LastHostHeader = context.Request.UserHostName;
                _LastHttpMethod = context.Request.HttpMethod;
                _LastRequestHeaders = new NameValueCollection(context.Request.Headers);
                _CurrentBody = null;
                _LastRequestContentLength = context.Request.HasEntityBody || context.Request.Headers["Content-Length"] != null
                    ? context.Request.ContentLength64
                    : -1;
                string? transferEncoding = context.Request.Headers["Transfer-Encoding"];
                _LastRequestChunked = transferEncoding != null && transferEncoding.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0;
                Uri requestUrl = context.Request.Url ?? throw new InvalidOperationException("Request URL is null.");
                _LastRawPathAndQuery = requestUrl.PathAndQuery;
                string absolutePath = Uri.UnescapeDataString(requestUrl.AbsolutePath ?? "/");
                Dictionary<string, string> query = ParseQueryString(requestUrl.Query);

                if (ValidateSignatures && RequestHasAuthorization(context.Request))
                {
                    string? failure = await ValidateSignatureAsync(context.Request, cancellationToken).ConfigureAwait(false);
                    _LastSignatureFailure = failure;

                    if (failure != null)
                    {
                        ErrorCode code = failure.StartsWith("BadDigest", StringComparison.Ordinal) ? ErrorCode.BadDigest : ErrorCode.SignatureDoesNotMatch;
                        await SendErrorAsync(context.Response, code, absolutePath).ConfigureAwait(false);
                        return;
                    }

                    Interlocked.Increment(ref _SignaturesValidated);
                }

                if (String.Equals(absolutePath, "/", StringComparison.Ordinal))
                {
                    await HandleServiceRouteAsync(context).ConfigureAwait(false);
                    return;
                }

                string trimmedPath = absolutePath.Trim('/');
                string[] segments = String.IsNullOrEmpty(trimmedPath)
                    ? Array.Empty<string>()
                    : trimmedPath.Split('/');

                if (segments.Length < 1)
                {
                    await SendErrorAsync(context.Response, ErrorCode.InvalidURI, absolutePath).ConfigureAwait(false);
                    return;
                }

                string bucketName = segments[0];
                string? key = segments.Length > 1 ? String.Join("/", segments.Skip(1)) : null;

                if (String.IsNullOrEmpty(key))
                {
                    if (String.Equals(context.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleBucketExistsAsync(context, bucketName).ConfigureAwait(false);
                    }
                    else if (String.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase)
                        && query.ContainsKey("list-type"))
                    {
                        await HandleBucketListAsync(context, bucketName, query).ConfigureAwait(false);
                    }
                    else if (String.Equals(context.Request.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase)
                        && query.ContainsKey("delete"))
                    {
                        await HandleObjectDeleteMultipleAsync(context, bucketName, cancellationToken).ConfigureAwait(false);
                    }
                    else if (String.Equals(context.Request.HttpMethod, "PUT", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleBucketWriteAsync(context, bucketName, cancellationToken).ConfigureAwait(false);
                    }
                    else if (String.Equals(context.Request.HttpMethod, "DELETE", StringComparison.OrdinalIgnoreCase))
                    {
                        await HandleBucketDeleteAsync(context, bucketName).ConfigureAwait(false);
                    }
                    else
                    {
                        await SendErrorAsync(context.Response, ErrorCode.MethodNotAllowed, absolutePath).ConfigureAwait(false);
                    }

                    return;
                }

                if (String.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase)
                    || String.Equals(context.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleObjectGetAsync(
                        context,
                        bucketName,
                        key,
                        String.Equals(context.Request.HttpMethod, "HEAD", StringComparison.OrdinalIgnoreCase)).ConfigureAwait(false);
                }
                else if (String.Equals(context.Request.HttpMethod, "PUT", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleObjectWriteAsync(context, bucketName, key, cancellationToken).ConfigureAwait(false);
                }
                else if (String.Equals(context.Request.HttpMethod, "DELETE", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleObjectDeleteAsync(context, bucketName, key).ConfigureAwait(false);
                }
                else
                {
                    await SendErrorAsync(context.Response, ErrorCode.MethodNotAllowed, absolutePath, key).ConfigureAwait(false);
                }
            }
            catch (Exception exception)
            {
                try
                {
                    string payload = "Synthetic server error: " + exception.Message;
                    await WriteResponseAsync(
                        context.Response,
                        500,
                        "text/plain",
                        Encoding.UTF8.GetBytes(payload),
                        true,
                        null).ConfigureAwait(false);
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
                    context.Response.Close();
                }
                catch (HttpListenerException)
                {
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }

        private async Task HandleObjectDeleteAsync(HttpListenerContext context, string bucketName, string key)
        {
            if (!RequestHasAuthorization(context.Request))
            {
                await SendErrorAsync(context.Response, ErrorCode.AccessDenied, "/" + bucketName + "/" + key, key).ConfigureAwait(false);
                return;
            }

            bool bucketMissing = false;

            _BucketsLock.EnterWriteLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                {
                    bucketMissing = true;
                }
                else
                {
                    bucket.Objects.Remove(key);
                }
            }
            finally
            {
                _BucketsLock.ExitWriteLock();
            }

            if (bucketMissing)
            {
                await SendErrorAsync(context.Response, ErrorCode.NoSuchBucket, "/" + bucketName + "/" + key, key).ConfigureAwait(false);
                return;
            }

            await WriteResponseAsync(context.Response, 204, "application/xml", Array.Empty<byte>(), false, null).ConfigureAwait(false);
        }

        private async Task HandleObjectDeleteMultipleAsync(HttpListenerContext context, string bucketName, CancellationToken cancellationToken)
        {
            if (!RequestHasAuthorization(context.Request))
            {
                await SendErrorAsync(context.Response, ErrorCode.AccessDenied, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            byte[] requestBody = await ReadRequestBodyAsync(context.Request, cancellationToken).ConfigureAwait(false);

            DeleteMultipleRequest request;

            try
            {
                request = _Serializer.DeserializeXml<DeleteMultipleRequest>(requestBody);
            }
            catch (Exception)
            {
                await SendErrorAsync(context.Response, ErrorCode.MalformedXML, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            bool bucketMissing = false;
            DeleteResult result = new DeleteResult();

            _BucketsLock.EnterWriteLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                {
                    bucketMissing = true;
                }
                else
                {
                    foreach (ObjectIdentifier identifier in request.Objects)
                    {
                        if (identifier == null || String.IsNullOrEmpty(identifier.Key)) continue;

                        if (bucket.Objects.Remove(identifier.Key))
                        {
                            if (!request.Quiet)
                            {
                                result.Deleted.Add(new DeletedObject(identifier.Key, identifier.VersionId));
                            }
                        }
                        else
                        {
                            result.Errors.Add(new DeleteError(
                                identifier.Key,
                                ErrorCode.NoSuchKey.ToString(),
                                "The specified key does not exist.",
                                identifier.VersionId));
                        }
                    }
                }
            }
            finally
            {
                _BucketsLock.ExitWriteLock();
            }

            if (bucketMissing)
            {
                await SendErrorAsync(context.Response, ErrorCode.NoSuchBucket, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            await SendXmlAsync(context.Response, 200, result, null).ConfigureAwait(false);
        }

        private async Task HandleObjectGetAsync(HttpListenerContext context, string bucketName, string key, bool headOnly)
        {
            long generatedLength;
            bool generated;

            lock (_GeneratedObjects)
            {
                generated = _GeneratedObjects.TryGetValue(bucketName + "/" + key, out generatedLength);
            }

            if (generated)
            {
                await SendGeneratedObjectAsync(context, bucketName, key, generatedLength, headOnly).ConfigureAwait(false);
                return;
            }

            bool bucketMissing = false;
            bool objectMissing = false;
            byte[]? data = null;
            string? contentType = null;
            Dictionary<string, string>? headers = null;

            _BucketsLock.EnterReadLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                {
                    bucketMissing = true;
                }
                else if (!bucket.Objects.TryGetValue(key, out S3LiteSyntheticObject? obj) || obj == null)
                {
                    objectMissing = true;
                }
                else
                {
                    headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    headers["ETag"] = "\"" + obj.ETag + "\"";
                    headers["x-amz-meta-s3b-last-modified"] = obj.LastModifiedUtc.ToString("o");
                    headers["x-amz-bucket-region"] = bucket.Region;
                    contentType = obj.ContentType;
                    data = (byte[])obj.Data.Clone();
                }
            }
            finally
            {
                _BucketsLock.ExitReadLock();
            }

            if (bucketMissing)
            {
                await SendErrorAsync(context.Response, ErrorCode.NoSuchBucket, "/" + bucketName + "/" + key, key, sendBody: !headOnly).ConfigureAwait(false);
                return;
            }

            if (objectMissing)
            {
                await SendErrorAsync(context.Response, ErrorCode.NoSuchKey, "/" + bucketName + "/" + key, key, sendBody: !headOnly).ConfigureAwait(false);
                return;
            }

            lock (_RepeatedObjectResponseHeaders)
            {
                foreach (string? name in _RepeatedObjectResponseHeaders.AllKeys)
                {
                    if (name == null) continue;
                    string[]? values = _RepeatedObjectResponseHeaders.GetValues(name);
                    if (values == null) continue;
                    foreach (string value in values)
                        context.Response.Headers.Add(name, value);
                }
            }

            byte[] payload = data ?? Array.Empty<byte>();
            long rangeStart;
            long rangeEnd;
            int range = ParseRange(context.Request.Headers["Range"], payload.LongLength, out rangeStart, out rangeEnd);

            if (range < 0)
            {
                await SendErrorAsync(context.Response, ErrorCode.InvalidRange, "/" + bucketName + "/" + key, key, sendBody: !headOnly).ConfigureAwait(false);
                return;
            }

            if (range > 0)
            {
                int sliceLength = (int)(rangeEnd - rangeStart + 1);
                byte[] slice = new byte[sliceLength];
                Array.Copy(payload, rangeStart, slice, 0, sliceLength);
                headers!["Content-Range"] = "bytes " + rangeStart.ToString() + "-" + rangeEnd.ToString() + "/" + payload.LongLength.ToString();
                await WriteResponseAsync(context.Response, 206, contentType, slice, !headOnly, headers).ConfigureAwait(false);
                return;
            }

            await WriteResponseAsync(context.Response, 200, contentType, payload, !headOnly, headers).ConfigureAwait(false);
        }

        private async Task SendGeneratedObjectAsync(HttpListenerContext context, string bucketName, string key, long length, bool headOnly)
        {
            long rangeStart;
            long rangeEnd;
            int range = ParseRange(context.Request.Headers["Range"], length, out rangeStart, out rangeEnd);

            if (range < 0)
            {
                await SendErrorAsync(context.Response, ErrorCode.InvalidRange, "/" + bucketName + "/" + key, key, sendBody: !headOnly).ConfigureAwait(false);
                return;
            }

            long start = range > 0 ? rangeStart : 0;
            long count = range > 0 ? (rangeEnd - rangeStart + 1) : length;

            HttpListenerResponse response = context.Response;
            response.StatusCode = range > 0 ? 206 : 200;
            response.ContentType = "application/octet-stream";
            response.Headers["ETag"] = "\"generated-" + length.ToString() + "\"";
            response.Headers["x-amz-meta-s3b-last-modified"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).ToString("o");
            if (range > 0) response.Headers["Content-Range"] = "bytes " + rangeStart.ToString() + "-" + rangeEnd.ToString() + "/" + length.ToString();
            response.ContentLength64 = count;

            if (headOnly || count == 0) return;

            byte[] buffer = new byte[65536];
            long sent = 0;

            try
            {
                while (sent < count)
                {
                    int chunk = (int)Math.Min(buffer.Length, count - sent);
                    S3LitePatternStream.Fill(buffer, 0, chunk, start + sent);
                    await response.OutputStream.WriteAsync(buffer, 0, chunk).ConfigureAwait(false);
                    sent += chunk;
                }
            }
            catch (HttpListenerException)
            {
                // Client disconnected before reading the whole object.
            }
            catch (IOException)
            {
                // Client disconnected before reading the whole object.
            }
            catch (ObjectDisposedException)
            {
            }
        }

        /// <summary>
        /// Parse a single "bytes=start-end" or "bytes=start-" range.  Returns 0 when there is no Range header,
        /// 1 when a satisfiable range was parsed, and -1 when the range is malformed or unsatisfiable.
        /// </summary>
        private static int ParseRange(string? header, long length, out long start, out long end)
        {
            start = 0;
            end = 0;
            if (String.IsNullOrWhiteSpace(header)) return 0;
            if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return -1;

            string spec = header.Substring(6).Trim();
            int dash = spec.IndexOf('-');
            if (dash <= 0) return -1;

            if (!Int64.TryParse(spec.Substring(0, dash), out start)) return -1;
            string endText = spec.Substring(dash + 1);

            if (String.IsNullOrEmpty(endText)) end = length - 1;
            else if (!Int64.TryParse(endText, out end)) return -1;

            if (end > length - 1) end = length - 1;
            if (start < 0 || start >= length || end < start) return -1;
            return 1;
        }

        private async Task HandleObjectWriteAsync(HttpListenerContext context, string bucketName, string key, CancellationToken cancellationToken)
        {
            if (!RequestHasAuthorization(context.Request))
            {
                await SendErrorAsync(context.Response, ErrorCode.AccessDenied, "/" + bucketName + "/" + key, key).ConfigureAwait(false);
                return;
            }

            bool sink;
            lock (_SinkBuckets)
            {
                sink = _SinkBuckets.Contains(bucketName);
            }

            if (sink)
            {
                await HandleSinkWriteAsync(context, cancellationToken).ConfigureAwait(false);
                return;
            }

            byte[] requestBody = await ReadRequestBodyAsync(context.Request, cancellationToken).ConfigureAwait(false);
            string contentType = context.Request.ContentType ?? "application/octet-stream";
            bool bucketMissing = false;

            _BucketsLock.EnterWriteLock();
            try
            {
                if (!_Buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                {
                    bucketMissing = true;
                }
                else if (bucket.Objects.TryGetValue(key, out S3LiteSyntheticObject? existing) && existing != null)
                {
                    existing.Update(requestBody, contentType);
                }
                else
                {
                    bucket.Objects.Add(key, new S3LiteSyntheticObject(key, requestBody, contentType));
                }
            }
            finally
            {
                _BucketsLock.ExitWriteLock();
            }

            if (bucketMissing)
            {
                await SendErrorAsync(context.Response, ErrorCode.NoSuchBucket, "/" + bucketName + "/" + key, key).ConfigureAwait(false);
                return;
            }

            await WriteResponseAsync(context.Response, 200, "application/xml", Array.Empty<byte>(), true, null).ConfigureAwait(false);
        }

        private async Task HandleServiceRouteAsync(HttpListenerContext context)
        {
            if (!String.Equals(context.Request.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase))
            {
                await SendErrorAsync(context.Response, ErrorCode.MethodNotAllowed, "/").ConfigureAwait(false);
                return;
            }

            if (!RequestHasAuthorization(context.Request))
            {
                await SendErrorAsync(context.Response, ErrorCode.AccessDenied, "/").ConfigureAwait(false);
                return;
            }

            ListAllMyBucketsResult result;

            _BucketsLock.EnterReadLock();
            try
            {
                List<Bucket> buckets = _Buckets.Values
                    .OrderBy(bucket => bucket.Name, StringComparer.Ordinal)
                    .Select(bucket => new Bucket(bucket.Name, bucket.CreatedUtc))
                    .ToList();

                result = new ListAllMyBucketsResult(_Owner, new Buckets(buckets));
            }
            finally
            {
                _BucketsLock.ExitReadLock();
            }

            await SendXmlAsync(context.Response, 200, result, null).ConfigureAwait(false);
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
                catch (HttpListenerException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                await HandleContextAsync(context, cancellationToken).ConfigureAwait(false);
            }
        }

        private async Task HandleSinkWriteAsync(HttpListenerContext context, CancellationToken cancellationToken)
        {
            long total = 0;

            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                if (_CurrentBody != null)
                {
                    hash.AppendData(_CurrentBody);
                    total = _CurrentBody.LongLength;
                }
                else
                {
                    byte[] buffer = new byte[81920];

                    while (true)
                    {
                        int read = await context.Request.InputStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                        if (read <= 0) break;
                        hash.AppendData(buffer, 0, read);
                        total += read;
                    }
                }

                _LastSinkLength = total;
                _LastSinkSha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }

            await WriteResponseAsync(context.Response, 200, "application/xml", Array.Empty<byte>(), true, null).ConfigureAwait(false);
        }

        private async Task<string?> ValidateSignatureAsync(HttpListenerRequest request, CancellationToken cancellationToken)
        {
            string authorization = request.Headers["Authorization"] ?? String.Empty;
            if (!authorization.StartsWith("AWS4-HMAC-SHA256 ", StringComparison.Ordinal)) return "unsupported authorization scheme";

            string credential = ParseAuthorizationValue(authorization, "Credential=");
            string signedHeaderList = ParseAuthorizationValue(authorization, "SignedHeaders=");
            string providedSignature = ParseAuthorizationValue(authorization, "Signature=");

            string[] scope = credential.Split('/');
            if (scope.Length != 5) return "malformed credential scope";
            if (!String.Equals(scope[0], AccessKey, StringComparison.Ordinal)) return "unknown access key";
            string region = scope[2];

            string? timestamp = request.Headers["x-amz-date"];
            if (String.IsNullOrEmpty(timestamp)) return "missing x-amz-date";

            string? contentSha256 = request.Headers["x-amz-content-sha256"];
            if (String.IsNullOrEmpty(contentSha256)) return "missing x-amz-content-sha256";

            bool unsigned = String.Equals(contentSha256, "UNSIGNED-PAYLOAD", StringComparison.Ordinal);
            byte[]? body = null;

            if (!unsigned)
            {
                body = await ReadRequestBodyAsync(request, cancellationToken).ConfigureAwait(false);
                _CurrentBody = body;

                string actual = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
                if (!String.Equals(actual, contentSha256, StringComparison.Ordinal))
                    return "BadDigest: x-amz-content-sha256 " + contentSha256 + " does not match the body hash " + actual;
            }

            NameValueCollection signingHeaders = new NameValueCollection();
            List<string> signedHeaders = new List<string>();

            foreach (string name in signedHeaderList.Split(';'))
            {
                string trimmed = name.Trim();
                if (trimmed.Length < 1) continue;

                string? value = request.Headers[trimmed];
                if (value == null) return "signed header '" + trimmed + "' was not received";

                signingHeaders[trimmed] = value;
                signedHeaders.Add(trimmed);
            }

            if (!signedHeaders.Contains("host")) return "host is not a signed header";

            string fullUrl = "http://" + request.Headers["Host"] + request.RawUrl;

            V4SignatureResult expected = new V4SignatureResult(
                timestamp,
                request.HttpMethod.ToUpperInvariant(),
                fullUrl,
                AccessKey,
                SecretKey,
                region,
                "s3",
                signingHeaders,
                signedHeaders,
                unsigned ? null : body,
                unsigned ? V4PayloadHashEnum.Unsigned : V4PayloadHashEnum.Signed);

            if (!String.Equals(expected.Signature, providedSignature, StringComparison.Ordinal))
                return "signature mismatch for " + request.HttpMethod + " " + request.RawUrl;

            return null;
        }

        private static string ParseAuthorizationValue(string authorization, string fieldPrefix)
        {
            int start = authorization.IndexOf(fieldPrefix, StringComparison.Ordinal);
            if (start < 0) return String.Empty;
            start += fieldPrefix.Length;

            int end = authorization.IndexOf(',', start);
            if (end < 0) end = authorization.Length;

            return authorization.Substring(start, end - start).Trim();
        }

        private async Task<byte[]> ReadRequestBodyAsync(HttpListenerRequest request, CancellationToken cancellationToken)
        {
            if (_CurrentBody != null) return _CurrentBody;

            using (MemoryStream stream = new MemoryStream())
            {
                await request.InputStream.CopyToAsync(stream, 81920, cancellationToken).ConfigureAwait(false);
                return stream.ToArray();
            }
        }

        private static bool RequestHasAuthorization(HttpListenerRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            return !String.IsNullOrWhiteSpace(request.Headers["Authorization"]);
        }

        private async Task SendErrorAsync(
            HttpListenerResponse response,
            ErrorCode errorCode,
            string resource,
            string? key = null,
            bool sendBody = true)
        {
            Error error = new Error(errorCode, key, null, Guid.NewGuid().ToString("N"), resource);
            string xml = _Serializer.SerializeXml(error);
            byte[] data = Encoding.UTF8.GetBytes(xml);

            await WriteResponseAsync(
                response,
                error.HttpStatusCode,
                "application/xml",
                data,
                sendBody,
                null).ConfigureAwait(false);
        }

        private async Task SendXmlAsync(HttpListenerResponse response, int statusCode, object payload, Dictionary<string, string>? headers)
        {
            string xml = _Serializer.SerializeXml(payload);
            byte[] data = Encoding.UTF8.GetBytes(xml);
            await WriteResponseAsync(response, statusCode, "application/xml", data, true, headers).ConfigureAwait(false);
        }

        private static async Task WriteResponseAsync(
            HttpListenerResponse response,
            int statusCode,
            string? contentType,
            byte[]? data,
            bool sendBody,
            Dictionary<string, string>? headers)
        {
            response.StatusCode = statusCode;
            response.ContentType = contentType ?? "application/octet-stream";

            if (headers != null)
            {
                foreach (KeyValuePair<string, string> header in headers)
                {
                    response.Headers[header.Key] = header.Value;
                }
            }

            byte[] payload = data ?? Array.Empty<byte>();
            response.ContentLength64 = payload.LongLength;

            if (sendBody && payload.Length > 0)
            {
                await response.OutputStream.WriteAsync(payload, 0, payload.Length).ConfigureAwait(false);
            }
        }
    }
}
