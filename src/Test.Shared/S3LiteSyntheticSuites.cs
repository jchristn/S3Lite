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
    using static Test.Shared.S3LiteSyntheticChunkedResponseTests;
    using static Test.Shared.S3LiteSyntheticGatewayTests;
    using static Test.Shared.S3LiteSyntheticObjectTests;
    using static Test.Shared.S3LiteSyntheticServiceTests;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Builds the Synthetic-Anonymous and Synthetic-Authenticated suites.
    /// </summary>
    internal static class S3LiteSyntheticSuites
    {
        internal static TestSuiteDescriptor BuildSyntheticAnonymousSuite(RequestTransportMode mode, bool chunked = false)
        {
            string suiteId = (chunked ? "Synthetic-Chunked-Anonymous-" : "Synthetic-Anonymous-") + ModeId(mode);
            string modeLabel = ModeLabel(mode);

            return new TestSuiteDescriptor(
                suiteId,
                "Synthetic anonymous and read-path behavior (" + modeLabel + (chunked ? ", chunked responses" : "") + ")",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "ServiceListBucketsDenied", "Service.ListBucketsAsync denies anonymous access using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticServiceListBucketsDeniedAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "BucketExistsTrue", "Bucket.ExistsAsync returns true for an existing bucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketExistsTrueAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "BucketExistsFalse", "Bucket.ExistsAsync returns false for a missing bucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketExistsFalseAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "BucketListAll", "Bucket.ListAsync returns all seeded objects using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketListAllAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "BucketListPrefix", "Bucket.ListAsync filters by prefix using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketListPrefixAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "BucketListDelimiter", "Bucket.ListAsync groups matching keys by delimiter using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketListDelimiterAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "BucketListDelimiterPaging", "Bucket.ListAsync pages through delimited results using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketListDelimiterPagingAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "BucketListContinuation", "Bucket.ListAsync paginates using continuation tokens with " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketListContinuationAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "BucketListMissingBucket", "Bucket.ListAsync reports NoSuchBucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketListMissingBucketAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectExistsTrue", "Object.ExistsAsync returns true for an existing object using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectExistsTrueAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectExistsFalse", "Object.ExistsAsync returns false for a missing object using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectExistsFalseAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectGetBytes", "Object.GetAsync returns the seeded payload using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectGetBytesAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectGetMetadata", "Object.GetMetadataAsync returns headers and metadata using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectGetMetadataAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectGetMetadataRepeatedHeaders", "Object.GetMetadataAsync and GetAsync tolerate repeated response headers using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectGetMetadataRepeatedHeadersAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectGetMissingObject", "Object.GetAsync reports NoSuchKey using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectGetMissingObjectAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectGetMissingBucket", "Object.GetAsync reports NoSuchBucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectGetMissingBucketAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectGetMetadataMissingObject", "Object.GetMetadataAsync reports 404 for a missing key using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectGetMetadataMissingObjectAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectWriteDenied", "Object.WriteAsync rejects anonymous writes using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectWriteDeniedAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectDeleteDenied", "Object.DeleteAsync rejects anonymous deletes using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectDeleteDeniedAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleDenied", "Object.DeleteMultipleAsync rejects anonymous batch deletes using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectDeleteMultipleDeniedAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "BucketWriteDenied", "Bucket.WriteAsync rejects anonymous bucket creation using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketWriteDeniedAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "BucketDeleteDenied", "Bucket.DeleteAsync rejects anonymous bucket deletion using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketDeleteDeniedAsync(mode, ct)))
                });
        }

        internal static TestSuiteDescriptor BuildSyntheticAuthenticatedSuite(RequestTransportMode mode, bool chunked = false)
        {
            string suiteId = (chunked ? "Synthetic-Chunked-Authenticated-" : "Synthetic-Authenticated-") + ModeId(mode);
            string modeLabel = ModeLabel(mode);
            List<TestCaseDescriptor> cases = new List<TestCaseDescriptor>
            {
                new TestCaseDescriptor(suiteId, "ServiceListBuckets", "Service.ListBucketsAsync returns buckets using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticServiceListBucketsAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "BucketCreateStoresRegion", "Bucket.WriteAsync creates a bucket and stores its region using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketCreateStoresRegionAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "BucketCreateExisting", "Bucket.WriteAsync reports conflict for an existing bucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketCreateExistingAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "BucketDeleteEmpty", "Bucket.DeleteAsync deletes an empty bucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketDeleteEmptyAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "BucketDeleteNonEmpty", "Bucket.DeleteAsync reports BucketNotEmpty using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketDeleteNonEmptyAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "BucketDeleteMissing", "Bucket.DeleteAsync reports NoSuchBucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticBucketDeleteMissingAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectWriteReadDeleteRoundTrip", "Object write, read, and delete round-trip succeeds using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectWriteReadDeleteRoundTripAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectOverwrite", "Object.WriteAsync overwrites existing content using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectOverwriteAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectWriteNullData", "Object.WriteAsync accepts null data and stores an empty object using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectWriteNullDataAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMissing", "Object.DeleteAsync succeeds when the object is already missing using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectDeleteMissingAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleRemovesObjects", "Object.DeleteMultipleAsync removes all supplied objects using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectDeleteMultipleRemovesObjectsAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleByKeys", "Object.DeleteMultipleAsync (keys overload) removes objects using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectDeleteMultipleByKeysAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMultiplePartialFailure", "Object.DeleteMultipleAsync reports per-object errors for missing keys using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectDeleteMultiplePartialFailureAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleQuiet", "Object.DeleteMultipleAsync quiet mode omits deleted entries using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectDeleteMultipleQuietAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleMissingBucket", "Object.DeleteMultipleAsync reports NoSuchBucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectDeleteMultipleMissingBucketAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectSpecialCharacterKey", "Object APIs round-trip keys with spaces using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectSpecialCharacterKeyAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectVersionIdParameter", "Object APIs accept versionId query parameters using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectVersionIdParameterAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "ObjectWriteMissingBucket", "Object.WriteAsync reports NoSuchBucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticObjectWriteMissingBucketAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "GatewayRoutingPathStyle", "Gateway routing sends to the gateway host while the SigV4 signature stays bound to the path-style upstream authority (non-standard port) using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticGatewayRoutingPathStyleAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "GatewayRoutingVirtualHosted", "Gateway routing keeps the SigV4 signature bound to the bucket-prefixed virtual-hosted upstream authority for a nested key using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticGatewayRoutingVirtualHostedAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "GatewayRoutingBasePath", "Gateway BasePath prefixes the sent path while the SigV4 signature stays bound to the un-prefixed upstream path (special-character key) using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticGatewayRoutingBasePathAsync(mode, ct))),
                new TestCaseDescriptor(suiteId, "GatewayRoutingPathRewrite", "Gateway PathRewrite transforms the sent path while the SigV4 signature stays bound to the untransformed upstream path using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticGatewayRoutingPathRewriteAsync(mode, ct))),
            };

            if (mode == RequestTransportMode.External)
            {
                cases.Add(new TestCaseDescriptor(
                    suiteId,
                    "CallerOwnedHttpClientUsableAfterRequest",
                    "The caller-supplied HttpClient remains usable after S3Lite requests",
                    S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestSyntheticCallerOwnedHttpClientUsableAfterRequestAsync(ct))));
            }

            return new TestSuiteDescriptor(suiteId, "Synthetic authenticated write-path behavior (" + modeLabel + (chunked ? ", chunked responses" : "") + ")", cases);
        }

        internal static TestSuiteDescriptor BuildSyntheticChunkedResponseSuite(RequestTransportMode mode)
        {
            string suiteId = "Synthetic-ChunkedResponses-" + ModeId(mode);
            string modeLabel = ModeLabel(mode);

            return new TestSuiteDescriptor(
                suiteId,
                "Synthetic responses sent with Transfer-Encoding: chunked (" + modeLabel + ")",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "ServerSendsChunkedEncoding", "The synthetic server sends Transfer-Encoding: chunked bodies and Content-Length HEAD responses using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(true, ct => TestChunkedServerSendsChunkedEncodingAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ListBuckets", "Service.ListBucketsAsync parses a chunked ListAllMyBucketsResult using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(true, ct => TestChunkedListBucketsAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ListObjects", "Bucket.ListAsync parses chunked ListBucketResult documents, including paging and prefixes using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(true, ct => TestChunkedListObjectsAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetBytes", "Object.GetAsync returns a chunked object body using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(true, ct => TestChunkedGetBytesAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetStreamGenerated", "Object.GetStreamAsync streams a 3 MiB chunked object byte-for-byte using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(true, ct => TestChunkedGetStreamGeneratedAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetToStreamGenerated", "Object.GetToStreamAsync copies a 3 MiB chunked object byte-for-byte using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(true, ct => TestChunkedGetToStreamGeneratedAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ErrorDocument", "Chunked S3 Error documents surface as WebException with the S3 error code using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(true, ct => TestChunkedErrorDocumentAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteThenRead", "An object with line breaks round-trips through a chunked GET using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(true, ct => TestChunkedWriteThenReadAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "DeleteMultiple", "Object.DeleteMultipleAsync parses a chunked DeleteResult using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(true, ct => TestChunkedDeleteMultipleAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "MultipartUpload", "Multipart create, list parts, and complete parse chunked responses using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(true, ct => TestChunkedMultipartUploadAsync(mode, ct)))
                });
        }
    }
}
