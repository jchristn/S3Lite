namespace S3Lite
{
    using System;

    /// <summary>
    /// Builds request URLs from the client's request style, protocol, hostname, port, and region.
    /// Thread safe for concurrent reads of the owning client's settings.
    /// </summary>
    internal sealed class S3UrlBuilder
    {
        private readonly S3Client _Client;

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="client">Owning client.</param>
        internal S3UrlBuilder(S3Client client)
        {
            _Client = client ?? throw new ArgumentNullException(nameof(client));
        }

        /// <summary>
        /// Build a URL for the service root, a bucket, or an object, with an optional version ID query parameter.
        /// </summary>
        /// <param name="bucket">Bucket, or null for the service root.</param>
        /// <param name="key">Key, or null for the bucket.</param>
        /// <param name="versionId">Version ID, or null.</param>
        /// <returns>URL.</returns>
        internal string Build(string? bucket = null, string? key = null, string? versionId = null)
        {
            S3QueryString query = new S3QueryString();
            query.Add(Constants.QueryVersionId, versionId);
            return BuildWithQuery(bucket, key, query);
        }

        /// <summary>
        /// Build a URL for the service root, a bucket, or an object, with query parameters.
        /// </summary>
        /// <param name="bucket">Bucket, or null for the service root.</param>
        /// <param name="key">Key, or null for the bucket.</param>
        /// <param name="query">Query parameters, or null.</param>
        /// <returns>URL.</returns>
        internal string BuildWithQuery(string? bucket, string? key, S3QueryString? query)
        {
            string url;
            if (_Client.RequestStyle == RequestStyleEnum.PathStyle) url = Constants.UrlPatternPathStyle;
            else if (_Client.RequestStyle == RequestStyleEnum.VirtualHostedStyle) url = Constants.UrlPatternVirtualHosted;
            else throw new ArgumentException("Unknown request style '" + _Client.RequestStyle.ToString() + "'.");

            if (_Client.Protocol == ProtocolEnum.Http) url = url.Replace("{protocol}", "http");
            else if (_Client.Protocol == ProtocolEnum.Https) url = url.Replace("{protocol}", "https");
            else throw new ArgumentException("Unknown protocol '" + _Client.Protocol.ToString() + "'.");

            url = url.Replace("{service}", "s3");

            if (String.IsNullOrEmpty(_Client.Region)) url = url.Replace("{region}.", "");
            else url = url.Replace("{region}.", _Client.Region + ".");

            url = url
                .Replace("{hostname}", _Client.Hostname)
                .Replace("{port}", _Client.Port.ToString());

            if (String.IsNullOrEmpty(bucket))
            {
                url = url
                    .Replace("{bucket}.", "")
                    .Replace("{bucket}/", "")
                    .Replace("{key}", "");
            }
            else
            {
                url = url.Replace("{bucket}", bucket);
                url = url.Replace("{key}", String.IsNullOrEmpty(key) ? "" : key);
            }

            if (query != null) url += query.ToString();
            return url;
        }

        /// <summary>
        /// Combine a gateway base path prefix with the signed upstream path.  A leading slash is added to the
        /// prefix if missing and a trailing slash is ignored, so "s3", "/s3" and "/s3/" all yield "/s3" + path.
        /// </summary>
        /// <param name="basePath">Gateway base path prefix.</param>
        /// <param name="signedPath">Signed upstream absolute path (begins with '/').</param>
        /// <returns>Combined absolute path.</returns>
        internal static string CombineGatewayPath(string basePath, string signedPath)
        {
            string prefix = basePath.Trim();
            if (!prefix.StartsWith("/")) prefix = "/" + prefix;
            prefix = prefix.TrimEnd('/');

            if (String.IsNullOrEmpty(signedPath)) signedPath = "/";
            else if (!signedPath.StartsWith("/")) signedPath = "/" + signedPath;

            return prefix + signedPath;
        }
    }
}
