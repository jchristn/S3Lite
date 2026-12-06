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
    using static Test.Shared.S3LiteSyntheticBucketTests;
    using static Test.Shared.S3LiteSyntheticGatewayTests;
    using static Test.Shared.S3LiteSyntheticObjectTests;
    using static Test.Shared.S3LiteSyntheticServiceTests;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Builds the Synthetic-Anonymous and Synthetic-Authenticated suites.
    /// </summary>
    internal static class S3LiteSyntheticSuites
    {
        internal static TestSuiteDescriptor BuildSyntheticAnonymousSuite(RequestTransportMode mode)
        {
            string suiteId = "Synthetic-Anonymous-" + ModeId(mode);
            string modeLabel = ModeLabel(mode);

            return new TestSuiteDescriptor(
                suiteId,
                "Synthetic anonymous and read-path behavior (" + modeLabel + ")",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "ServiceListBucketsDenied", "Service.ListBucketsAsync denies anonymous access using " + modeLabel, ct => TestSyntheticServiceListBucketsDeniedAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "BucketExistsTrue", "Bucket.ExistsAsync returns true for an existing bucket using " + modeLabel, ct => TestSyntheticBucketExistsTrueAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "BucketExistsFalse", "Bucket.ExistsAsync returns false for a missing bucket using " + modeLabel, ct => TestSyntheticBucketExistsFalseAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "BucketListAll", "Bucket.ListAsync returns all seeded objects using " + modeLabel, ct => TestSyntheticBucketListAllAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "BucketListPrefix", "Bucket.ListAsync filters by prefix using " + modeLabel, ct => TestSyntheticBucketListPrefixAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "BucketListContinuation", "Bucket.ListAsync paginates using continuation tokens with " + modeLabel, ct => TestSyntheticBucketListContinuationAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "BucketListMissingBucket", "Bucket.ListAsync reports NoSuchBucket using " + modeLabel, ct => TestSyntheticBucketListMissingBucketAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectExistsTrue", "Object.ExistsAsync returns true for an existing object using " + modeLabel, ct => TestSyntheticObjectExistsTrueAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectExistsFalse", "Object.ExistsAsync returns false for a missing object using " + modeLabel, ct => TestSyntheticObjectExistsFalseAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectGetBytes", "Object.GetAsync returns the seeded payload using " + modeLabel, ct => TestSyntheticObjectGetBytesAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectGetMetadata", "Object.GetMetadataAsync returns headers and metadata using " + modeLabel, ct => TestSyntheticObjectGetMetadataAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectGetMetadataRepeatedHeaders", "Object.GetMetadataAsync and GetAsync tolerate repeated response headers using " + modeLabel, ct => TestSyntheticObjectGetMetadataRepeatedHeadersAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectGetMissingObject", "Object.GetAsync reports NoSuchKey using " + modeLabel, ct => TestSyntheticObjectGetMissingObjectAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectGetMissingBucket", "Object.GetAsync reports NoSuchBucket using " + modeLabel, ct => TestSyntheticObjectGetMissingBucketAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectGetMetadataMissingObject", "Object.GetMetadataAsync reports 404 for a missing key using " + modeLabel, ct => TestSyntheticObjectGetMetadataMissingObjectAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectWriteDenied", "Object.WriteAsync rejects anonymous writes using " + modeLabel, ct => TestSyntheticObjectWriteDeniedAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectDeleteDenied", "Object.DeleteAsync rejects anonymous deletes using " + modeLabel, ct => TestSyntheticObjectDeleteDeniedAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleDenied", "Object.DeleteMultipleAsync rejects anonymous batch deletes using " + modeLabel, ct => TestSyntheticObjectDeleteMultipleDeniedAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "BucketWriteDenied", "Bucket.WriteAsync rejects anonymous bucket creation using " + modeLabel, ct => TestSyntheticBucketWriteDeniedAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "BucketDeleteDenied", "Bucket.DeleteAsync rejects anonymous bucket deletion using " + modeLabel, ct => TestSyntheticBucketDeleteDeniedAsync(mode, ct))
                });
        }

        internal static TestSuiteDescriptor BuildSyntheticAuthenticatedSuite(RequestTransportMode mode)
        {
            string suiteId = "Synthetic-Authenticated-" + ModeId(mode);
            string modeLabel = ModeLabel(mode);
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(suiteId, "ServiceListBuckets", "Service.ListBucketsAsync returns buckets using " + modeLabel, ct => TestSyntheticServiceListBucketsAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "BucketCreateStoresRegion", "Bucket.WriteAsync creates a bucket and stores its region using " + modeLabel, ct => TestSyntheticBucketCreateStoresRegionAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "BucketCreateExisting", "Bucket.WriteAsync reports conflict for an existing bucket using " + modeLabel, ct => TestSyntheticBucketCreateExistingAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "BucketDeleteEmpty", "Bucket.DeleteAsync deletes an empty bucket using " + modeLabel, ct => TestSyntheticBucketDeleteEmptyAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "BucketDeleteNonEmpty", "Bucket.DeleteAsync reports BucketNotEmpty using " + modeLabel, ct => TestSyntheticBucketDeleteNonEmptyAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "BucketDeleteMissing", "Bucket.DeleteAsync reports NoSuchBucket using " + modeLabel, ct => TestSyntheticBucketDeleteMissingAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectWriteReadDeleteRoundTrip", "Object write, read, and delete round-trip succeeds using " + modeLabel, ct => TestSyntheticObjectWriteReadDeleteRoundTripAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectOverwrite", "Object.WriteAsync overwrites existing content using " + modeLabel, ct => TestSyntheticObjectOverwriteAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectWriteNullData", "Object.WriteAsync accepts null data and stores an empty object using " + modeLabel, ct => TestSyntheticObjectWriteNullDataAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMissing", "Object.DeleteAsync succeeds when the object is already missing using " + modeLabel, ct => TestSyntheticObjectDeleteMissingAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleRemovesObjects", "Object.DeleteMultipleAsync removes all supplied objects using " + modeLabel, ct => TestSyntheticObjectDeleteMultipleRemovesObjectsAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleByKeys", "Object.DeleteMultipleAsync (keys overload) removes objects using " + modeLabel, ct => TestSyntheticObjectDeleteMultipleByKeysAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMultiplePartialFailure", "Object.DeleteMultipleAsync reports per-object errors for missing keys using " + modeLabel, ct => TestSyntheticObjectDeleteMultiplePartialFailureAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleQuiet", "Object.DeleteMultipleAsync quiet mode omits deleted entries using " + modeLabel, ct => TestSyntheticObjectDeleteMultipleQuietAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleMissingBucket", "Object.DeleteMultipleAsync reports NoSuchBucket using " + modeLabel, ct => TestSyntheticObjectDeleteMultipleMissingBucketAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectSpecialCharacterKey", "Object APIs round-trip keys with spaces using " + modeLabel, ct => TestSyntheticObjectSpecialCharacterKeyAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectVersionIdParameter", "Object APIs accept versionId query parameters using " + modeLabel, ct => TestSyntheticObjectVersionIdParameterAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "ObjectWriteMissingBucket", "Object.WriteAsync reports NoSuchBucket using " + modeLabel, ct => TestSyntheticObjectWriteMissingBucketAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "GatewayRoutingPathStyle", "Gateway routing sends to the gateway host while the SigV4 signature stays bound to the path-style upstream authority (non-standard port) using " + modeLabel, ct => TestSyntheticGatewayRoutingPathStyleAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "GatewayRoutingVirtualHosted", "Gateway routing keeps the SigV4 signature bound to the bucket-prefixed virtual-hosted upstream authority for a nested key using " + modeLabel, ct => TestSyntheticGatewayRoutingVirtualHostedAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "GatewayRoutingBasePath", "Gateway BasePath prefixes the sent path while the SigV4 signature stays bound to the un-prefixed upstream path (special-character key) using " + modeLabel, ct => TestSyntheticGatewayRoutingBasePathAsync(mode, ct)),
                new TestCaseDescriptor(suiteId, "GatewayRoutingPathRewrite", "Gateway PathRewrite transforms the sent path while the SigV4 signature stays bound to the untransformed upstream path using " + modeLabel, ct => TestSyntheticGatewayRoutingPathRewriteAsync(mode, ct)),
            };

            if (mode == RequestTransportMode.External)
            {
                cases.Add(new TestCaseDescriptor(
                    suiteId,
                    "CallerOwnedHttpClientUsableAfterRequest",
                    "The caller-supplied HttpClient remains usable after S3Lite requests",
                    ct => TestSyntheticCallerOwnedHttpClientUsableAfterRequestAsync(ct)));
            }

            return new TestSuiteDescriptor(suiteId, "Synthetic authenticated write-path behavior (" + modeLabel + ")", cases);
        }
    }
}
