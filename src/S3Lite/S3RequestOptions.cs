namespace S3Lite
{
    using System;
    using System.Collections.Specialized;
    using System.IO;
    using System.Net.Http;

    /// <summary>
    /// Describes one S3 request for <see cref="S3RequestExecutor"/>: the operation, target, headers, and body.
    /// Not thread safe; create one per request.
    /// </summary>
    internal sealed class S3RequestOptions
    {
        /// <summary>
        /// Telemetry operation name, from <see cref="S3LiteTelemetryNames"/>.
        /// </summary>
        internal string Operation { get; set; }

        /// <summary>
        /// HTTP method.
        /// </summary>
        internal HttpMethod Method { get; set; }

        /// <summary>
        /// Request URL.
        /// </summary>
        internal string Url { get; set; }

        /// <summary>
        /// Bucket, may be null.
        /// </summary>
        internal string? Bucket { get; set; }

        /// <summary>
        /// Key, may be null.
        /// </summary>
        internal string? Key { get; set; }

        /// <summary>
        /// Caller-supplied headers.  Copied into the request; never modified.  May be null.
        /// </summary>
        internal NameValueCollection? Headers { get; set; }

        /// <summary>
        /// Headers set by S3Lite, applied after the caller's headers.  May be null.
        /// </summary>
        internal NameValueCollection? RequiredHeaders { get; set; }

        /// <summary>
        /// Content type, may be null.
        /// </summary>
        internal string? ContentType { get; set; }

        /// <summary>
        /// Body as bytes, may be null.  Ignored when <see cref="Stream"/> is set.
        /// </summary>
        internal byte[]? Data { get; set; }

        /// <summary>
        /// Body as a stream, may be null.  Exactly <see cref="ContentLength"/> bytes are read from its current position.
        /// </summary>
        internal Stream? Stream { get; set; }

        /// <summary>
        /// Number of bytes to send from <see cref="Stream"/>.
        /// </summary>
        internal long ContentLength { get; set; }

        /// <summary>
        /// Prefix for log messages, for example "[S3Object] Write ".
        /// </summary>
        internal string LogHeader { get; set; } = "[S3Lite] ";

        /// <summary>
        /// Invoked with the operation scope (may be null) when the request fails, before the scope records the failure.
        /// </summary>
        internal Action<OperationScope?, Exception>? OnFailure { get; set; } = null;

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="operation">Telemetry operation name.</param>
        /// <param name="method">HTTP method.</param>
        /// <param name="url">Request URL.</param>
        internal S3RequestOptions(string operation, HttpMethod method, string url)
        {
            if (String.IsNullOrEmpty(operation)) throw new ArgumentNullException(nameof(operation));
            if (String.IsNullOrEmpty(url)) throw new ArgumentNullException(nameof(url));
            Operation = operation;
            Method = method ?? throw new ArgumentNullException(nameof(method));
            Url = url;
        }
    }
}
