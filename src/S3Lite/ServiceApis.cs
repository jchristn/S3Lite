namespace S3Lite
{
    using System;
    using System.Collections.Specialized;
    using System.Net;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Amazon S3 service APIs.
    /// Thread safe: methods may be called concurrently.  Caller-supplied header collections are copied and never modified.
    /// </summary>
    public class ServiceApis
    {
        #region Private-Members

        private readonly string _Header = "[S3Service] ";
        private readonly S3Client _Client;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="client">S3 client.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> is null.</exception>
        public ServiceApis(S3Client client)
        {
            _Client = client ?? throw new ArgumentNullException(nameof(client));
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// List buckets.
        /// </summary>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>List my buckets result.</returns>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<ListAllMyBucketsResult> ListBucketsAsync(
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            S3RequestOptions options = new S3RequestOptions(S3LiteTelemetryNames.OperationListBuckets, HttpMethod.Get, _Client.Urls.Build());
            options.Headers = headers;
            options.LogHeader = _Header + "ListBucketsAsync ";

            return await _Client.Executor.ExecuteAsync<ListAllMyBucketsResult>(
                options,
                (resp, op) => S3RequestExecutor.ReadResponse<ListAllMyBucketsResult>(op, () => _Client.Serializer.DeserializeXml<ListAllMyBucketsResult>(resp.DataAsString)),
                null,
                token).ConfigureAwait(false);
        }

        #endregion
    }
}
