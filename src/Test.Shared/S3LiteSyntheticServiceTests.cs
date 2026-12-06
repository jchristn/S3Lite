namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using AWSSignatureGenerator;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteSyntheticConstants;
    using static Test.Shared.S3LiteSyntheticHarness;

    /// <summary>
    /// Synthetic service API and HttpClient ownership tests.
    /// </summary>
    internal static class S3LiteSyntheticServiceTests
    {
        internal static async Task TestSyntheticCallerOwnedHttpClientUsableAfterRequestAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.External, true, async (server, httpClient, client, ct) =>
            {
                bool exists = await client.Bucket.ExistsAsync(SyntheticBucketName, token: ct).ConfigureAwait(false);
                AssertTrue(exists, "Seeded bucket should exist.");

                using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Head, server.BaseUrl + "/" + SyntheticBucketName);
                using HttpResponseMessage response = await httpClient!.SendAsync(request, ct).ConfigureAwait(false);

                AssertEqual(200, (int)response.StatusCode, "direct HttpClient HEAD status");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticServiceListBucketsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                ListAllMyBucketsResult result = await client.Service.ListBucketsAsync(token: ct).ConfigureAwait(false);

                AssertNotNull(result, "list buckets result");
                AssertNotNull(result.Owner, "list buckets owner");
                AssertNotNull(result.Buckets, "list buckets container");
                AssertTrue(result.Buckets.BucketList.Any(bucket => String.Equals(bucket.Name, SyntheticBucketName, StringComparison.Ordinal)), "Synthetic bucket should appear in the bucket list.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticServiceListBucketsDeniedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Service.ListBucketsAsync(token: ct),
                    exception => AssertWebException(exception, 403, ErrorCode.AccessDenied.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
