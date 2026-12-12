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
    using System.Xml.Linq;
    using AWSSignatureGenerator;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteSyntheticConstants;
    using static Test.Shared.S3LiteSyntheticHarness;
    using static Test.Shared.S3LiteTestHelpers;
    using static Test.Shared.S3LiteTestSuites;

    /// <summary>
    /// Synthetic bucket API tests.
    /// </summary>
    internal static class S3LiteSyntheticBucketTests
    {
        internal static async Task TestSyntheticBucketCreateExistingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Bucket.WriteAsync(SyntheticBucketName, server.Region, token: ct),
                    exception => AssertWebException(exception, 409, ErrorCode.BucketAlreadyOwnedByYou.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketCreateStoresRegionAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string bucketName = GenerateBucketName();
                string region = "eu-central-9";

                client.WithRegion(region);
                await client.Bucket.WriteAsync(bucketName, region, token: ct).ConfigureAwait(false);

                AssertTrue(server.BucketExists(bucketName), "Bucket should exist after creation.");
                AssertEqual(region, server.GetBucketRegion(bucketName), "stored bucket region");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketDeleteDeniedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Bucket.DeleteAsync(SyntheticBucketName, token: ct),
                    exception => AssertWebException(exception, 403, ErrorCode.AccessDenied.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketDeleteEmptyAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string bucketName = GenerateBucketName();
                await client.Bucket.WriteAsync(bucketName, server.Region, token: ct).ConfigureAwait(false);
                await client.Bucket.DeleteAsync(bucketName, token: ct).ConfigureAwait(false);

                AssertFalse(server.BucketExists(bucketName), "Bucket should not exist after deletion.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketDeleteMissingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string bucketName = GenerateBucketName();

                await AssertThrowsAsync<WebException>(
                    () => client.Bucket.DeleteAsync(bucketName, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchBucket.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketDeleteNonEmptyAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string bucketName = GenerateBucketName();
                await client.Bucket.WriteAsync(bucketName, server.Region, token: ct).ConfigureAwait(false);
                await client.Object.WriteAsync(bucketName, "contents.txt", GetBytes("content"), "text/plain", token: ct).ConfigureAwait(false);

                await AssertThrowsAsync<WebException>(
                    () => client.Bucket.DeleteAsync(bucketName, token: ct),
                    exception => AssertWebException(exception, 409, ErrorCode.BucketNotEmpty.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketExistsFalseAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                bool exists = await client.Bucket.ExistsAsync(SyntheticMissingBucketName, token: ct).ConfigureAwait(false);
                AssertFalse(exists, "Missing bucket should not exist.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketExistsTrueAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                bool exists = await client.Bucket.ExistsAsync(SyntheticBucketName, token: ct).ConfigureAwait(false);
                AssertTrue(exists, "Seeded bucket should exist.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketListAllAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                ListBucketResult result = await client.Bucket.ListAsync(SyntheticBucketName, token: ct).ConfigureAwait(false);

                AssertEqual(4, result.Contents.Count, "list-all object count");
                AssertTrue(result.Contents.Any(metadata => String.Equals(metadata.Key, SyntheticHelloKey, StringComparison.Ordinal)), "List should contain hello.txt.");
                AssertTrue(result.Contents.Any(metadata => String.Equals(metadata.Key, SyntheticFolderKeyOne, StringComparison.Ordinal)), "List should contain folder/one.txt.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketListContinuationAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                ListBucketResult firstPage = await client.Bucket.ListAsync(SyntheticBucketName, maxKeys: 2, token: ct).ConfigureAwait(false);

                AssertEqual(2, firstPage.Contents.Count, "first page count");
                AssertTrue(firstPage.IsTruncated, "First page should be truncated.");
                AssertTrue(!String.IsNullOrWhiteSpace(firstPage.NextContinuationToken), "First page should include a continuation token.");

                ListBucketResult secondPage = await client.Bucket.ListAsync(
                    SyntheticBucketName,
                    continuationToken: firstPage.NextContinuationToken,
                    maxKeys: 2,
                    token: ct).ConfigureAwait(false);

                AssertEqual(2, secondPage.Contents.Count, "second page count");
                AssertFalse(secondPage.IsTruncated, "Second page should not be truncated.");
                AssertTrue(String.IsNullOrWhiteSpace(secondPage.NextContinuationToken), "Second page should not include a continuation token.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketListMissingBucketAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Bucket.ListAsync(SyntheticMissingBucketName, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchBucket.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketListPrefixAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                ListBucketResult result = await client.Bucket.ListAsync(SyntheticBucketName, prefix: "folder/", token: ct).ConfigureAwait(false);

                AssertEqual(2, result.Contents.Count, "prefix-filtered object count");
                AssertTrue(result.Contents.All(metadata => metadata.Key != null && metadata.Key.StartsWith("folder/", StringComparison.Ordinal)), "All listed keys should match the supplied prefix.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketListDelimiterAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                using (HttpClient rawClient = server.CreateHttpClient())
                {
                    string xml = await rawClient.GetStringAsync(
                        server.BaseUrl + "/" + SyntheticBucketName + "/?list-type=2&delimiter=%2F", ct).ConfigureAwait(false);
                    List<XElement> wrappers = XDocument.Parse(xml).Root!.Elements("CommonPrefixes").ToList();
                    AssertEqual(2, wrappers.Count, "common-prefix XML wrapper count");
                    AssertTrue(wrappers.All(wrapper => wrapper.Elements("Prefix").Count() == 1), "Each common-prefix wrapper should contain one prefix.");
                    AssertTrue(wrappers.Any(wrapper => wrapper.Element("Prefix")!.Value == "folder/"), "XML should contain the folder/ prefix.");
                    AssertTrue(wrappers.Any(wrapper => wrapper.Element("Prefix")!.Value == "other/"), "XML should contain the other/ prefix.");
                }

                ListBucketResult result = await client.Bucket.ListAsync(
                    bucket: SyntheticBucketName,
                    prefix: null,
                    marker: null,
                    continuationToken: null,
                    maxKeys: 1000,
                    delimiter: "/",
                    headers: null,
                    token: ct).ConfigureAwait(false);

                AssertEqual(1, result.Contents.Count, "delimiter-filtered object count");
                AssertEqual(SyntheticHelloKey, result.Contents[0].Key, "delimiter-filtered object key");
                AssertEqual(2, result.CommonPrefixes.Prefixes.Count, "delimiter common-prefix count");
                AssertTrue(result.CommonPrefixes.Prefixes.Contains("folder/"), "List should include the folder/ common prefix.");
                AssertTrue(result.CommonPrefixes.Prefixes.Contains("other/"), "List should include the other/ common prefix.");
                AssertEqual(3, result.KeyCount, "delimiter result key count");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketListDelimiterPagingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                List<string> keys = new List<string>();
                List<string> prefixes = new List<string>();
                string? continuationToken = null;
                int pages = 0;

                do
                {
                    ListBucketResult page = await client.Bucket.ListAsync(
                        SyntheticBucketName, continuationToken: continuationToken, maxKeys: 1, delimiter: "/", token: ct).ConfigureAwait(false);
                    AssertEqual(1, page.Contents.Count + page.CommonPrefixes.Prefixes.Count, "entries per page");
                    AssertEqual("/", page.Delimiter, "page delimiter");
                    keys.AddRange(page.Contents.Select(item => item.Key!));
                    prefixes.AddRange(page.CommonPrefixes.Prefixes);
                    continuationToken = page.IsTruncated ? page.NextContinuationToken : null;
                    pages++;
                }
                while (continuationToken != null && pages < 10);

                AssertEqual(3, pages, "page count");
                AssertEqual(SyntheticHelloKey, String.Join(",", keys), "paged keys");
                AssertEqual("folder/,other/", String.Join(",", prefixes), "paged common prefixes");

                ListBucketResult undelimited = await client.Bucket.ListAsync(SyntheticBucketName, token: ct).ConfigureAwait(false);
                AssertNull(undelimited.Delimiter, "delimiter of an undelimited listing");
                AssertEqual(0, undelimited.CommonPrefixes.Prefixes.Count, "common prefixes of an undelimited listing");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticBucketWriteDeniedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Bucket.WriteAsync(GenerateBucketName(), server.Region, token: ct),
                    exception => AssertWebException(exception, 403, ErrorCode.AccessDenied.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
