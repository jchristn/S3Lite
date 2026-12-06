namespace Test.Shared
{
    using System;
    using System.Collections.Specialized;
    using System.Threading;

    /// <summary>
    /// What the synthetic server observed about the most recent request, for test assertions.
    /// The server handles one request at a time, so plain fields are sufficient; counters use Interlocked.
    /// </summary>
    internal sealed class S3LiteSyntheticRequestLog
    {
        private int _SignaturesValidated = 0;

        /// <summary>
        /// Host header of the most recent request.
        /// </summary>
        internal string? HostHeader { get; set; }

        /// <summary>
        /// HTTP method of the most recent request.
        /// </summary>
        internal string? HttpMethod { get; set; }

        /// <summary>
        /// Raw, still percent-encoded, path and query of the most recent request.
        /// </summary>
        internal string? RawPathAndQuery { get; set; }

        /// <summary>
        /// Headers of the most recent request.
        /// </summary>
        internal NameValueCollection? Headers { get; set; }

        /// <summary>
        /// Content-Length of the most recent request, or -1 when absent.
        /// </summary>
        internal long ContentLength { get; set; } = -1;

        /// <summary>
        /// True if the most recent request used chunked transfer encoding.
        /// </summary>
        internal bool Chunked { get; set; } = false;

        /// <summary>
        /// Bytes received by the most recent upload to a sink bucket, or -1.
        /// </summary>
        internal long SinkLength { get; set; } = -1;

        /// <summary>
        /// Lowercase hex SHA-256 of the most recent upload to a sink bucket, or null.
        /// </summary>
        internal string? SinkSha256 { get; set; }

        /// <summary>
        /// Reason the most recent signature validation failed, or null.
        /// </summary>
        internal string? SignatureFailure { get; set; }

        /// <summary>
        /// Number of requests whose signature validated successfully.
        /// </summary>
        internal int SignaturesValidated
        {
            get
            {
                return Volatile.Read(ref _SignaturesValidated);
            }
        }

        /// <summary>
        /// Record a successful signature validation.
        /// </summary>
        internal void RecordSignatureValidated()
        {
            Interlocked.Increment(ref _SignaturesValidated);
        }

        /// <summary>
        /// Record the request line, headers, and framing of a new request.
        /// </summary>
        /// <param name="request">Request.</param>
        internal void RecordRequest(S3LiteSyntheticRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            HostHeader = request.Request.UserHostName;
            HttpMethod = request.Request.HttpMethod;
            Headers = new NameValueCollection(request.Request.Headers);
            ContentLength = request.Request.HasEntityBody || request.Request.Headers["Content-Length"] != null
                ? request.Request.ContentLength64
                : -1;
            string? transferEncoding = request.Request.Headers["Transfer-Encoding"];
            Chunked = transferEncoding != null && transferEncoding.IndexOf("chunked", StringComparison.OrdinalIgnoreCase) >= 0;
            RawPathAndQuery = request.Request.Url != null ? request.Request.Url.PathAndQuery : null;
        }
    }
}
