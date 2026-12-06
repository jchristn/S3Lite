namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// One request received by the synthetic server: the parsed route, query, and a cached request body.
    /// Not thread safe; used by a single request.
    /// </summary>
    internal sealed class S3LiteSyntheticRequest
    {
        private byte[]? _Body = null;

        /// <summary>
        /// Listener context.
        /// </summary>
        internal HttpListenerContext Context { get; }

        /// <summary>
        /// Request.
        /// </summary>
        internal HttpListenerRequest Request
        {
            get
            {
                return Context.Request;
            }
        }

        /// <summary>
        /// Response.
        /// </summary>
        internal HttpListenerResponse Response
        {
            get
            {
                return Context.Response;
            }
        }

        /// <summary>
        /// Uppercase HTTP method.
        /// </summary>
        internal string Method { get; }

        /// <summary>
        /// Unescaped absolute path.
        /// </summary>
        internal string AbsolutePath { get; }

        /// <summary>
        /// Bucket name, or null for the service root.
        /// </summary>
        internal string? BucketName { get; }

        /// <summary>
        /// Object key, or null for bucket and service requests.
        /// </summary>
        internal string? Key { get; }

        /// <summary>
        /// Resource path used in error responses.
        /// </summary>
        internal string Resource
        {
            get
            {
                if (BucketName == null) return "/";
                return Key == null ? "/" + BucketName : "/" + BucketName + "/" + Key;
            }
        }

        /// <summary>
        /// Decoded query parameters; value-less parameters map to an empty string.
        /// </summary>
        internal Dictionary<string, string> Query { get; }

        /// <summary>
        /// True when the request carries an Authorization header.
        /// </summary>
        internal bool HasAuthorization
        {
            get
            {
                return !String.IsNullOrWhiteSpace(Request.Headers["Authorization"]);
            }
        }

        /// <summary>
        /// True when the body has already been read and cached.
        /// </summary>
        internal bool BodyCached
        {
            get
            {
                return _Body != null;
            }
        }

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="context">Listener context.</param>
        internal S3LiteSyntheticRequest(HttpListenerContext context)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            Uri url = context.Request.Url ?? throw new InvalidOperationException("Request URL is null.");

            Method = context.Request.HttpMethod.ToUpperInvariant();
            AbsolutePath = Uri.UnescapeDataString(url.AbsolutePath ?? "/");
            Query = ParseQueryString(url.Query);

            string trimmed = AbsolutePath.Trim('/');
            string[] segments = String.IsNullOrEmpty(trimmed) ? Array.Empty<string>() : trimmed.Split('/');
            BucketName = segments.Length > 0 ? segments[0] : null;
            Key = segments.Length > 1 ? String.Join("/", segments.Skip(1)) : null;
        }

        /// <summary>
        /// Read the whole request body, once.  Later calls return the cached body.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Body.</returns>
        internal async Task<byte[]> ReadBodyAsync(CancellationToken cancellationToken)
        {
            if (_Body != null) return _Body;

            using (MemoryStream stream = new MemoryStream())
            {
                await Request.InputStream.CopyToAsync(stream, 81920, cancellationToken).ConfigureAwait(false);
                _Body = stream.ToArray();
                return _Body;
            }
        }

        /// <summary>
        /// The cached body, or null when the body has not been read.
        /// </summary>
        /// <returns>Body or null.</returns>
        internal byte[]? CachedBody()
        {
            return _Body;
        }

        /// <summary>
        /// True if the query contains the parameter.
        /// </summary>
        /// <param name="name">Parameter name.</param>
        /// <returns>True if present.</returns>
        internal bool HasQuery(string name)
        {
            return Query.ContainsKey(name);
        }

        /// <summary>
        /// Query parameter value, or null.
        /// </summary>
        /// <param name="name">Parameter name.</param>
        /// <returns>Value or null.</returns>
        internal string? QueryValue(string name)
        {
            return Query.TryGetValue(name, out string? value) ? value : null;
        }

        private static Dictionary<string, string> ParseQueryString(string query)
        {
            Dictionary<string, string> values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (String.IsNullOrEmpty(query)) return values;

            string trimmed = query.StartsWith("?", StringComparison.Ordinal) ? query.Substring(1) : query;
            if (String.IsNullOrEmpty(trimmed)) return values;

            foreach (string pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                int separatorIndex = pair.IndexOf('=');
                if (separatorIndex >= 0)
                {
                    string key = Uri.UnescapeDataString(pair.Substring(0, separatorIndex));
                    values[key] = Uri.UnescapeDataString(pair.Substring(separatorIndex + 1));
                }
                else
                {
                    values[Uri.UnescapeDataString(pair)] = String.Empty;
                }
            }

            return values;
        }
    }
}
