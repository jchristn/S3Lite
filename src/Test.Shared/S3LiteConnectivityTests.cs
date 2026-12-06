namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteObjectLifecycleTests;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Connectivity suite: live endpoint reachability and bucket access.
    /// </summary>
    internal static class S3LiteConnectivityTests
    {
        internal static TestSuiteDescriptor BuildConnectivitySuite(S3LiteTestSettings settings)
        {
            string suiteId = "Connectivity";
            S3LiteTestContext context = new S3LiteTestContext(settings);
            string bucketRequiredReason = "Set S3LITE_TEST_BUCKET or pass --bucket to run bucket and object connectivity tests.";
            string credentialsRequiredReason = "Provide credentials to run Service.ListBucketsAsync.";

            return new TestSuiteDescriptor(
                suiteId,
                "Connectivity and read operations",
                new List<TestCaseDescriptor>
                {
                    settings.HasCredentials
                        ? new TestCaseDescriptor(
                            suiteId,
                            "ListBuckets",
                            "Service.ListBucketsAsync returns a bucket list",
                            ct => TestListBucketsAsync(context, ct))
                        : CreateSkipCase(
                            suiteId,
                            "ListBuckets",
                            "Service.ListBucketsAsync returns a bucket list",
                            credentialsRequiredReason),
                    settings.HasBucket
                        ? new TestCaseDescriptor(
                            suiteId,
                            "BucketExists",
                            "Bucket.ExistsAsync confirms the configured bucket",
                            ct => TestBucketExistsAsync(context, ct))
                        : CreateSkipCase(
                            suiteId,
                            "BucketExists",
                            "Bucket.ExistsAsync confirms the configured bucket",
                            bucketRequiredReason),
                    settings.HasBucket
                        ? new TestCaseDescriptor(
                            suiteId,
                            "BucketList",
                            "Bucket.ListAsync returns object metadata",
                            ct => TestBucketListAsync(context, ct))
                        : CreateSkipCase(
                            suiteId,
                            "BucketList",
                            "Bucket.ListAsync returns object metadata",
                            bucketRequiredReason),
                    settings.HasBucket
                        ? new TestCaseDescriptor(
                            suiteId,
                            "BucketExistsWithCustomHttpClient",
                            "Bucket.ExistsAsync works with a caller-supplied HttpClient",
                            ct => TestBucketExistsWithCustomHttpClientAsync(context, ct))
                        : CreateSkipCase(
                            suiteId,
                            "BucketExistsWithCustomHttpClient",
                            "Bucket.ExistsAsync works with a caller-supplied HttpClient",
                            bucketRequiredReason),
                    settings.HasBucket
                        ? new TestCaseDescriptor(
                            suiteId,
                            "MissingObjectReturnsFalse",
                            "Object.ExistsAsync returns false for a missing key",
                            ct => TestMissingObjectAsync(context, ct))
                        : CreateSkipCase(
                            suiteId,
                            "MissingObjectReturnsFalse",
                            "Object.ExistsAsync returns false for a missing key",
                            bucketRequiredReason)
                });
        }

        internal static async Task TestListBucketsAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            ListAllMyBucketsResult result = await client.Service.ListBucketsAsync(token: cancellationToken).ConfigureAwait(false);
            Buckets buckets = result.Buckets ?? throw new InvalidOperationException("ListBucketsAsync returned a null bucket container.");
            List<Bucket> bucketList = buckets.BucketList ?? throw new InvalidOperationException("ListBucketsAsync returned a null bucket collection.");

            Require(result != null, "ListBucketsAsync returned null.");
            Require(bucketList.Count >= 0, "Bucket list count was invalid.");
        }

        internal static async Task TestBucketExistsAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            bool exists = await client.Bucket.ExistsAsync(context.BucketName, token: cancellationToken).ConfigureAwait(false);
            Require(exists, "Configured bucket '" + context.BucketName + "' was not found.");
        }

        internal static async Task TestBucketListAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            ListBucketResult result = await client.Bucket.ListAsync(context.BucketName, token: cancellationToken).ConfigureAwait(false);
            List<ObjectMetadata> contents = result.Contents ?? throw new InvalidOperationException("Bucket.ListAsync returned a null contents collection.");

            Require(result != null, "Bucket.ListAsync returned null.");
            Require(contents.Count >= 0, "Contents count was invalid.");
        }

        internal static async Task TestBucketExistsWithCustomHttpClientAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using HttpClient httpClient = new HttpClient();
            httpClient.Timeout = TimeSpan.FromSeconds(30);

            S3Client client = context.CreateClient(httpClient);
            bool exists = await client.Bucket.ExistsAsync(context.BucketName, token: cancellationToken).ConfigureAwait(false);

            Require(Object.ReferenceEquals(httpClient, client.HttpClient), "S3Client did not retain the caller-supplied HttpClient instance.");
            Require(exists, "Configured bucket '" + context.BucketName + "' was not found when using a caller-supplied HttpClient.");
        }
    }
}
