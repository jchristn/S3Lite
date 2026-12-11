namespace S3Lite
{
    using System;
    using System.Collections.Specialized;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Amazon S3 bucket APIs.
    /// Thread safe: methods may be called concurrently.  Caller-supplied header collections are copied and never modified.
    /// </summary>
    public class BucketApis
    {
        #region Private-Members

        private readonly string _Header = "[S3Bucket] ";
        private readonly S3Client _Client;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="client">S3 client.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> is null.</exception>
        public BucketApis(S3Client client)
        {
            _Client = client ?? throw new ArgumentNullException(nameof(client));
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Check bucket existence.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>True if the bucket exists, false if the server returned 404.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails with a status other than 404, or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<bool> ExistsAsync(
            string bucket,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationHeadBucket, HttpMethod.Head, bucket, null, headers, "Exists ");
            return await _Client.Executor.ExecuteAsync<bool>(options, (resp, op) => true, () => false, token).ConfigureAwait(false);
        }

        /// <summary>
        /// List the contents of a bucket (ListObjectsV2).  Query values are percent-encoded.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="prefix">Prefix, or null.</param>
        /// <param name="marker">Marker (start-after key), or null.</param>
        /// <param name="continuationToken">Continuation token from a previous truncated result, or null.</param>
        /// <param name="maxKeys">Maximum key count.  Default 1000, minimum 1, maximum 1000.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <param name="delimiter">Delimiter used to group matching keys into common prefixes, or null.</param>
        /// <returns>List bucket result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> is null or empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxKeys"/> is less than 1 or greater than 1000.</exception>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<ListBucketResult> ListAsync(
            string bucket,
            string? prefix = null,
            string? marker = null,
            string? continuationToken = null,
            int maxKeys = 1000,
            NameValueCollection? headers = null,
            CancellationToken token = default,
            string? delimiter = null)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (maxKeys < 1 || maxKeys > 1000) throw new ArgumentOutOfRangeException(nameof(maxKeys));

            S3QueryString query = new S3QueryString()
                .Add(Constants.QueryListType, "2")
                .Add(Constants.QueryMaxKeys, maxKeys.ToString())
                .Add(Constants.QueryPrefix, prefix)
                .Add(Constants.QueryDelimiter, delimiter)
                .Add(Constants.QueryMarker, marker)
                .Add(Constants.QueryContinuationToken, continuationToken);

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationListObjects, HttpMethod.Get, bucket, query, headers, "List ");
            return await _Client.Executor.ExecuteAsync<ListBucketResult>(
                options,
                (resp, op) =>
                {
                    ListBucketResult result = S3RequestExecutor.ReadResponse<ListBucketResult>(op, () => _Client.Serializer.DeserializeXml<ListBucketResult>(resp.DataAsString));
                    S3LiteTelemetry.RecordListed(op, result.Contents != null ? result.Contents.Count : 0, result.IsTruncated);
                    return result;
                },
                null,
                token).ConfigureAwait(false);
        }

        /// <summary>
        /// Create a bucket.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="region">Region, sent as the location constraint.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> or <paramref name="region"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task WriteAsync(
            string bucket,
            string region,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(region)) throw new ArgumentNullException(nameof(region));

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationCreateBucket, HttpMethod.Put, bucket, null, headers, "Write ");
            options.ContentType = Constants.ContentTypeXml;
            options.Data = Encoding.UTF8.GetBytes(_Client.Serializer.SerializeXml(new CreateBucketConfiguration { LocationConstraint = region }));
            await _Client.Executor.ExecuteAsync<bool>(options, (resp, op) => true, null, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Delete a bucket.  The bucket must be empty.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task DeleteAsync(
            string bucket,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationDeleteBucket, HttpMethod.Delete, bucket, null, headers, "Delete ");
            await _Client.Executor.ExecuteAsync<bool>(options, (resp, op) => true, null, token).ConfigureAwait(false);
        }

        #endregion

        #region Private-Methods

        private S3RequestOptions Request(string operation, HttpMethod method, string bucket, S3QueryString? query, NameValueCollection? headers, string logLabel)
        {
            S3RequestOptions options = new S3RequestOptions(operation, method, _Client.Urls.BuildWithQuery(bucket, null, query));
            options.Bucket = bucket;
            options.Headers = headers;
            options.LogHeader = _Header + logLabel;
            return options;
        }

        #endregion
    }
}
