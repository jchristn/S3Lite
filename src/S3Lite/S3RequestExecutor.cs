namespace S3Lite
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;
    using AWSSignatureGenerator;
    using RestWrapper;

    /// <summary>
    /// Builds, signs, sends, and classifies S3 requests for the API classes, including telemetry and logging.
    /// Thread safe for concurrent requests: no per-request state is kept on the instance.
    /// </summary>
    internal sealed class S3RequestExecutor
    {
        private const string _TelemetryNoResponse = "no response";

        private readonly S3Client _Client;
        private readonly string _Header = "[S3Lite] ";

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="client">Owning client.</param>
        internal S3RequestExecutor(S3Client client)
        {
            _Client = client ?? throw new ArgumentNullException(nameof(client));
        }

        /// <summary>
        /// Send a request inside an operation scope and classify the response.  2xx responses are passed to
        /// <paramref name="onSuccess"/>; a 404 is passed to <paramref name="onNotFound"/> when supplied; any other status
        /// throws a WebException built from the S3 Error document.  The response is disposed before returning.
        /// </summary>
        /// <typeparam name="T">Result type.</typeparam>
        /// <param name="options">Request description.</param>
        /// <param name="onSuccess">Produces the result from a 2xx response.  Runs before the operation is marked successful.</param>
        /// <param name="onNotFound">Produces the result for a 404 response, or null to treat 404 as an error.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Result.</returns>
        internal async Task<T> ExecuteAsync<T>(
            S3RequestOptions options,
            Func<RestResponse, OperationScope?, T> onSuccess,
            Func<T>? onNotFound,
            CancellationToken token)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (onSuccess == null) throw new ArgumentNullException(nameof(onSuccess));

            using (OperationScope? op = OperationScope.Start(_Client, options.Operation, options.Method.Method, options.Bucket, options.Key))
            {
                try
                {
                    using (RestRequest req = CreateRequest(options))
                    using (RestResponse? resp = await SendAsync(req, options, token, op).ConfigureAwait(false))
                    {
                        if (resp == null)
                        {
                            _Client.Logger?.Invoke(options.LogHeader + "no response from " + options.Url);
                            throw new WebException(Constants.NoRestResponseExceptionMessage + options.Url);
                        }

                        if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                        {
                            _Client.Logger?.Invoke(options.LogHeader + resp.StatusCode + " response from " + options.Url);
                            T result = onSuccess(resp, op);
                            op?.Succeed();
                            return result;
                        }

                        if (resp.StatusCode == 404 && onNotFound != null)
                        {
                            _Client.Logger?.Invoke(options.LogHeader + resp.StatusCode + " response from " + options.Url);
                            op?.NotFound();
                            return onNotFound();
                        }

                        string body = resp.DataAsString;
                        _Client.Logger?.Invoke(options.LogHeader + "request failed" + Environment.NewLine + body);
                        throw _Client.Errors.Build(resp.StatusCode, options.Url, null, body);
                    }
                }
                catch (Exception e)
                {
                    options.OnFailure?.Invoke(op, e);
                    op?.Fail(e);
                    throw;
                }
            }
        }

        /// <summary>
        /// Read or parse a response body inside the response telemetry stage.
        /// </summary>
        /// <typeparam name="T">Result type.</typeparam>
        /// <param name="op">Operation scope, may be null.</param>
        /// <param name="read">Reads the body.</param>
        /// <returns>Result.</returns>
        internal static T ReadResponse<T>(OperationScope? op, Func<T> read)
        {
            if (read == null) throw new ArgumentNullException(nameof(read));

            using (StageScope? stage = op?.StartStage(S3LiteTelemetryNames.StageResponse))
            {
                try
                {
                    return read();
                }
                catch (Exception e)
                {
                    stage?.Fail(e);
                    throw;
                }
            }
        }

        /// <summary>
        /// Create a RestRequest from a request description.  The caller's headers are copied into a new collection
        /// so the caller's collection is never modified and can be reused across requests.
        /// </summary>
        /// <param name="options">Request description.</param>
        /// <returns>RestRequest; the caller must dispose it.</returns>
        internal RestRequest CreateRequest(S3RequestOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));

            RestRequest req = BuildRestRequest(options.Method, options.Url);
            _Client.Logger?.Invoke(options.LogHeader + options.Method.Method + " " + options.Url);

            NameValueCollection headers = CopyHeaders(options.Headers);
            if (options.RequiredHeaders != null)
            {
                foreach (string? key in options.RequiredHeaders.AllKeys)
                {
                    if (key == null) continue;
                    headers.Set(key, options.RequiredHeaders.Get(key));
                }
            }

            req.Headers = headers;
            if (!String.IsNullOrEmpty(options.ContentType)) req.ContentType = options.ContentType;
            return req;
        }

        /// <summary>
        /// Send a request built by <see cref="CreateRequest"/> using the body described by the options.
        /// </summary>
        /// <param name="req">Request.</param>
        /// <param name="options">Request description.</param>
        /// <param name="token">Cancellation token.</param>
        /// <param name="op">Operation scope, may be null.</param>
        /// <returns>Response, or null when no response was received.</returns>
        internal Task<RestResponse?> SendAsync(RestRequest req, S3RequestOptions options, CancellationToken token, OperationScope? op)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (options.Stream != null) return BuildRestResponse(req, options.Stream, options.ContentLength, token, op);
            return BuildRestResponse(req, options.Data, token, op);
        }

        /// <summary>
        /// Create a RESTful request with standard headers.
        /// </summary>
        /// <param name="method">HTTP method.</param>
        /// <param name="url">URL.</param>
        /// <param name="contentType">Content type.</param>
        /// <returns>RestRequest.</returns>
        internal RestRequest BuildRestRequest(HttpMethod method, string url, string? contentType = null)
        {
            RestRequest req;

            if (_Client.HttpClient != null)
                req = new RestRequest(url, method, contentType, _Client.HttpClient);
            else
                req = new RestRequest(url, method, contentType);

            req.Headers.Add(Constants.HeaderUserAgent, Constants.HeaderUserAgentValue);

            if (!String.IsNullOrEmpty(contentType))
                req.Headers.Add(Constants.HeaderContentType, contentType);

            _Client.Logger?.Invoke(_Header + "returning REST request: " + method.ToString() + " " + url);
            return req;
        }

        /// <summary>
        /// Sign (when credentials are configured) and send a request with a byte array body.
        /// The payload is hashed and included in the SigV4 signature.
        /// </summary>
        /// <param name="req">RestRequest.</param>
        /// <param name="data">Body, may be null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <param name="operation">Telemetry scope for the calling operation, may be null.</param>
        /// <returns>RestResponse.</returns>
        internal Task<RestResponse?> BuildRestResponse(RestRequest req, byte[]? data = null, CancellationToken token = default, OperationScope? operation = null)
        {
            return SendInternalAsync(req, data, null, 0, token, operation);
        }

        /// <summary>
        /// Sign (when credentials are configured) and send a request with a streamed body.  Exactly
        /// <paramref name="contentLength"/> bytes are read from the stream, starting at its current position, without buffering.
        /// The payload is signed as UNSIGNED-PAYLOAD so the stream is read only once.
        /// </summary>
        /// <param name="req">RestRequest.</param>
        /// <param name="data">Readable stream containing the request body.</param>
        /// <param name="contentLength">Number of bytes to send from the stream.</param>
        /// <param name="token">Cancellation token.</param>
        /// <param name="operation">Telemetry scope for the calling operation, may be null.</param>
        /// <returns>RestResponse.</returns>
        internal Task<RestResponse?> BuildRestResponse(RestRequest req, Stream data, long contentLength, CancellationToken token = default, OperationScope? operation = null)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (contentLength < 0) throw new ArgumentOutOfRangeException(nameof(contentLength));
            return SendInternalAsync(req, null, data, contentLength, token, operation);
        }

        /// <summary>
        /// Copy a header collection, preserving repeated values.  Returns an empty case-insensitive collection for null.
        /// </summary>
        /// <param name="source">Source headers, may be null.</param>
        /// <returns>New collection.</returns>
        internal static NameValueCollection CopyHeaders(NameValueCollection? source)
        {
            NameValueCollection ret = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
            if (source == null) return ret;

            foreach (string? key in source.AllKeys)
            {
                if (key == null) continue;
                string[]? values = source.GetValues(key);
                if (values == null)
                {
                    ret.Add(key, null);
                    continue;
                }

                foreach (string value in values) ret.Add(key, value);
            }

            return ret;
        }

        private async Task<RestResponse?> SendInternalAsync(
            RestRequest req,
            byte[]? data,
            Stream? stream,
            long contentLength,
            CancellationToken token,
            OperationScope? operation)
        {
            if (req == null) throw new ArgumentNullException(nameof(req));

            string header = _Header + req.Method.ToString() + " " + req.Url + ": ";
            string timestamp = DateTime.UtcNow.ToString(Constants.TimestampFormatCompact);
            bool streaming = stream != null;
            string hash = streaming ? Constants.UnsignedPayload : S3Hashing.ToHex(S3Hashing.Sha256(data)).ToLower();

            Uri uri = new Uri(req.Url);

            if (req.Headers == null)
                req.Headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);

            if (req.Headers.AllKeys.Contains(Constants.HeaderHost))
                req.Headers.Remove(Constants.HeaderHost);

            // For standard ports (80 for HTTP, 443 for HTTPS), omit the port from the host header;
            // AWS signature verification expects this format.
            bool isStandardPort = (uri.Scheme == "https" && uri.Port == 443) ||
                                  (uri.Scheme == "http" && uri.Port == 80);
            string hostHeader = isStandardPort ? uri.Host : uri.Host + ":" + uri.Port.ToString();

            if (!req.Headers.AllKeys.Contains(Constants.HeaderAmazonDate))
                req.Headers.Add(Constants.HeaderAmazonDate, timestamp);

            if (streaming && req.Headers.AllKeys.Contains(Constants.HeaderAmazonContentSha256))
                req.Headers.Remove(Constants.HeaderAmazonContentSha256);

            if (!req.Headers.AllKeys.Contains(Constants.HeaderAmazonContentSha256))
                req.Headers.Add(Constants.HeaderAmazonContentSha256, hash);

            NameValueCollection signingHeaders = new NameValueCollection(req.Headers);
            signingHeaders.Add(Constants.HeaderHost, hostHeader);
            signingHeaders = SortNameValueCollection(signingHeaders);
            req.Headers = SortNameValueCollection(req.Headers);

            Sign(req, timestamp, signingHeaders, data, streaming, operation);
            ApplyGateway(req);

            RestResponse? resp;

            using (StageScope? sendStage = operation?.StartStage(S3LiteTelemetryNames.StageSend))
            {
                // Injected after signing so the propagation headers are never part of the SigV4 signature.
                if (_Client.Telemetry.Enable && _Client.Telemetry.PropagateContext) InjectTraceContext(req, Activity.Current);

                try
                {
                    if (stream != null && contentLength > 0)
                    {
                        req.BufferSize = _Client.StreamBufferSize;

                        using (BoundedReadStream body = new BoundedReadStream(stream, contentLength))
                        {
                            resp = await req.SendAsync(contentLength, body, token).ConfigureAwait(false);
                        }
                    }
                    else if (!streaming && data != null && data.Length > 0)
                    {
                        resp = await req.SendAsync(data, token).ConfigureAwait(false);
                    }
                    else if (!streaming && data != null && !String.IsNullOrEmpty(req.ContentType))
                    {
                        // Empty body with a content type (CreateMultipartUpload, empty-object writes): RestWrapper would drop
                        // the Content-Type header, which sets the object's content type.
                        resp = await S3EmptyBodySender.SendAsync(req, _Client.HttpClient, token).ConfigureAwait(false);
                    }
                    else
                    {
                        resp = await req.SendAsync(token).ConfigureAwait(false);
                    }
                }
                catch (Exception e)
                {
                    sendStage?.Fail(e);
                    throw;
                }

                if (resp == null) sendStage?.Fail(_TelemetryNoResponse);
            }

            if (resp != null && operation != null)
            {
                string? requestId = null;
                try { requestId = resp.Headers?.Get(Constants.HeaderAmazonRequestId); } catch (Exception) { }
                long? requestBytes = streaming ? contentLength : (data != null ? (long?)data.Length : 0);
                long? responseBytes = resp.ContentLength > 0 ? (long?)resp.ContentLength : null;
                operation.SetResponse(resp.StatusCode, requestId, requestBytes, responseBytes);
            }

            if (resp != null)
            {
                resp.Time.End = DateTime.UtcNow;

                if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                    _Client.Logger?.Invoke(header + resp.StatusCode + " (" + resp.Time.TotalMs + "ms)");
                else
                    _Client.Logger?.Invoke(header + resp.StatusCode + " (" + resp.Time.TotalMs + "ms)" + Environment.NewLine + resp.DataAsString);
            }
            else
            {
                _Client.Logger?.Invoke(header + "(null)");
            }

            return resp;
        }

        private void Sign(RestRequest req, string timestamp, NameValueCollection signingHeaders, byte[]? data, bool streaming, OperationScope? operation)
        {
            if (!_Client.HasCredentials)
            {
                _Client.Logger?.Invoke(_Header + "anonymous access mode, skipping request signing");
                return;
            }

            StageScope? signStage = operation?.StartStage(S3LiteTelemetryNames.StageSign);

            try
            {
                V4SignatureResult signature;

                if (streaming)
                {
                    signature = new V4SignatureResult(
                        timestamp,
                        req.Method.ToString().ToUpper(),
                        req.Url,
                        _Client.AccessKey,
                        _Client.SecretKey,
                        _Client.Region,
                        "s3",
                        signingHeaders,
                        null,
                        V4PayloadHashEnum.Unsigned);
                }
                else
                {
                    signature = new V4SignatureResult(
                        timestamp,
                        req.Method.ToString().ToUpper(),
                        req.Url,
                        _Client.AccessKey,
                        _Client.SecretKey,
                        _Client.Region,
                        "s3",
                        signingHeaders,
                        data);
                }

                if (_Client.Debug.Signatures)
                    _Client.Logger?.Invoke(_Header + Environment.NewLine + signature);

                req.Authorization.Raw = signature.AuthorizationHeader;
            }
            catch (Exception e)
            {
                signStage?.Fail(e);
                throw;
            }
            finally
            {
                signStage?.Dispose();
            }
        }

        private void ApplyGateway(RestRequest req)
        {
            GatewayConfig? gateway = _Client.Gateway;
            if (gateway == null || String.IsNullOrEmpty(gateway.Hostname)) return;

            // Redirect the connection (scheme/host/port) to the gateway while the signature stays bound to the upstream
            // request authority.  The signature was already computed from req.Url (the upstream URL), so its signed Host is
            // the upstream authority: bucket.s3.region.hostname for virtual-hosted-style, or s3.region.hostname[:port] for
            // path-style.  The transport derives the Host header from the rewritten URL, so the gateway receives
            // Host = the gateway host and is expected to rewrite it back to the upstream authority before forwarding.
            // Only scheme, host, port, and (with BasePath or PathRewrite) path change here; the query, body, and
            // signature are untouched.  This is not a forward/CONNECT proxy: for that, leave Gateway null and supply an
            // HttpClient configured with a WebProxy.
            int gatewayPort = gateway.Port > 0 ? gateway.Port : _Client.Port;
            UriBuilder ub = new UriBuilder(req.Url);
            if (gateway.Protocol.HasValue)
                ub.Scheme = gateway.Protocol.Value == ProtocolEnum.Https ? "https" : "http";
            ub.Host = gateway.Hostname;
            ub.Port = gatewayPort;

            if (gateway.PathRewrite != null)
                ub.Path = gateway.PathRewrite(ub.Path);
            else if (gateway.BasePath != null && gateway.BasePath.Length > 0)
                ub.Path = S3UrlBuilder.CombineGatewayPath(gateway.BasePath, ub.Path);

            req.Url = ub.ToString();
        }

        private static void InjectTraceContext(RestRequest req, Activity? activity)
        {
            try
            {
                if (activity == null || activity.IdFormat != ActivityIdFormat.W3C) return;
                if (req.Headers == null) req.Headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
                if (!String.IsNullOrEmpty(req.Headers.Get("traceparent"))) return;

                req.Headers.Set("traceparent", activity.Id);
                if (!String.IsNullOrEmpty(activity.TraceStateString)) req.Headers.Set("tracestate", activity.TraceStateString);
            }
            catch (Exception)
            {
            }
        }

        private static NameValueCollection SortNameValueCollection(NameValueCollection nvc)
        {
            SortedDictionary<string, string?> sorted = new SortedDictionary<string, string?>(StringComparer.InvariantCultureIgnoreCase);

            foreach (string? key in nvc.AllKeys)
            {
                if (key == null) continue;
                sorted.Add(key, nvc.Get(key));
            }

            NameValueCollection ret = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);

            foreach (KeyValuePair<string, string?> kvp in sorted)
            {
                ret.Add(kvp.Key, kvp.Value);
            }

            return ret;
        }
    }
}
