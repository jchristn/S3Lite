namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using Touchstone.Core;
    using static Test.Shared.S3LiteMultipartFailureTests;
    using static Test.Shared.S3LiteMultipartGuardTests;
    using static Test.Shared.S3LiteMultipartHighLevelTests;
    using static Test.Shared.S3LiteMultipartInternalTests;
    using static Test.Shared.S3LiteMultipartLargeTests;
    using static Test.Shared.S3LiteMultipartLowLevelTests;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Builds the multipart test suites.
    /// </summary>
    internal static class S3LiteMultipartSuites
    {
        internal static TestSuiteDescriptor BuildMultipartGuardSuite()
        {
            string suiteId = "Multipart-Guards";

            return new TestSuiteDescriptor(
                suiteId,
                "Multipart argument validation and option defaults",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "LowLevelGuards", "Low-level multipart calls reject invalid arguments before issuing requests", ct => TestLowLevelGuardsAsync()),
                    new TestCaseDescriptor(suiteId, "HighLevelGuards", "UploadAsync, UploadFileAsync, and UploadFromFactoryAsync reject invalid arguments", ct => TestHighLevelGuardsAsync()),
                    new TestCaseDescriptor(suiteId, "OptionGuards", "MultipartUploadOptions exposes documented defaults and rejects out-of-range values", ct => TestOptionGuardsAsync())
                });
        }

        internal static TestSuiteDescriptor BuildMultipartInternalSuite()
        {
            string suiteId = "Multipart-Internal";

            return new TestSuiteDescriptor(
                suiteId,
                "Multipart part planning, query encoding, XML documents, and error detection",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "PartPlanning", "Part size planning grows parts to fit the part count and enforces the size limit", ct => TestPartPlanningAsync()),
                    new TestCaseDescriptor(suiteId, "QueryEncoding", "Query strings encode flags, upload IDs, versionId, and UTF-8 values per RFC 3986", ct => TestQueryEncodingAsync()),
                    new TestCaseDescriptor(suiteId, "XmlDocuments", "Multipart request and response documents serialize and deserialize", ct => TestXmlDocumentsAsync()),
                    new TestCaseDescriptor(suiteId, "ErrorDocumentDetection", "An Error document in a 200 response is detected", ct => TestErrorDocumentDetectionAsync()),
                    new TestCaseDescriptor(suiteId, "HeaderCopy", "Caller header collections are copied, never modified", ct => TestHeaderCopyAsync())
                });
        }

        internal static TestSuiteDescriptor BuildSyntheticMultipartSuite(RequestTransportMode mode, bool chunked = false)
        {
            string suiteId = (chunked ? "Synthetic-Chunked-Multipart-" : "Synthetic-Multipart-") + ModeId(mode);
            string m = ModeLabel(mode);

            return new TestSuiteDescriptor(
                suiteId,
                "Synthetic multipart uploads (" + m + (chunked ? ", chunked responses" : "") + ")",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "LowLevelRoundTrip", "Create, upload parts, list parts, and complete using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestLowLevelRoundTripAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ListPartsPaging", "ListPartsAsync pages with part number markers using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestListPartsPagingAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "ListUploadsPrefixPaging", "ListMultipartUploadsAsync filters by prefix and pages using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestListUploadsPrefixPagingAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "AbortDiscardsUpload", "AbortMultipartUploadAsync discards the upload and later calls report NoSuchUpload using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestAbortDiscardsUploadAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "CompleteRejectsInvalidParts", "CompleteMultipartUploadAsync reports InvalidPart, EntityTooSmall, and NoSuchUpload using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestCompleteRejectsInvalidPartsAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "CompleteErrorWithOkStatus", "CompleteMultipartUploadAsync throws for a 200 response with an Error body using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestCompleteErrorWithOkStatusAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "HeadersReusedAcrossRequests", "One header collection can be reused across signed requests using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestHeadersReusedAcrossRequestsAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "UploadBelowThreshold", "UploadAsync uses a single PUT at or below the threshold using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestUploadBelowThresholdAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "UploadEmpty", "UploadAsync uploads an empty object with a single PUT using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestUploadEmptyAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "UploadNonSeekable", "UploadAsync uploads a non-seekable stream in parts using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestUploadNonSeekableMultipartAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "UploadPositionedStream", "UploadAsync starts at the stream's current position using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestUploadPositionedStreamAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "UploadProgress", "UploadAsync reports monotonic, complete progress using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestUploadProgressAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "UploadPartSizeGrows", "UploadAsync grows the part size to fit MaximumPartCount using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestPartSizeGrowsToFitPartCountAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "UploadFileSequential", "UploadFileAsync uploads one part at a time by default using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestUploadFileAsync(mode, 1, ct))),
                    new TestCaseDescriptor(suiteId, "UploadFileConcurrent", "UploadFileAsync uploads up to four parts concurrently using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestUploadFileAsync(mode, 4, ct))),
                    new TestCaseDescriptor(suiteId, "UploadFromFactory", "UploadFromFactoryAsync opens one stream per part and bounds concurrency using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestUploadFromFactoryAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "FactoryNonSeekableRejected", "UploadFromFactoryAsync rejects a non-seekable stream and aborts using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestFactoryNonSeekableRejectedAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "PartFailureAborts", "A failed part aborts the upload and rethrows the original error using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestPartFailureAbortsAsync(mode, 1, ct))),
                    new TestCaseDescriptor(suiteId, "PartFailureAbortsConcurrent", "A failed concurrent part cancels the others, aborts, and rethrows the original error using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestPartFailureAbortsAsync(mode, 4, ct))),
                    new TestCaseDescriptor(suiteId, "AbortFailureRecorded", "A failed abort is attached to the original exception using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestAbortFailureRecordedAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "AbortOnFailureDisabled", "AbortOnFailure false leaves the upload and reports its ID using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestAbortOnFailureDisabledAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "CancellationAborts", "Cancellation mid-upload aborts and throws OperationCanceledException using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestCancellationAbortsAsync(mode, 1, ct))),
                    new TestCaseDescriptor(suiteId, "CancellationAbortsConcurrent", "Cancellation during concurrent parts aborts and throws OperationCanceledException using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestCancellationAbortsAsync(mode, 4, ct))),
                    new TestCaseDescriptor(suiteId, "CompleteErrorAborts", "A 200 Error response from complete aborts the upload using " + m, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestCompleteErrorAbortsAsync(mode, ct)))
                });
        }

        internal static TestSuiteDescriptor BuildSyntheticMultipartLargeSuite(RequestTransportMode mode)
        {
            string suiteId = "Synthetic-Multipart-Large-" + ModeId(mode);
            string m = ModeLabel(mode);

            return new TestSuiteDescriptor(
                suiteId,
                "Synthetic 64 MiB multipart uploads with bounded memory (" + m + ")",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "LargeSequentialUpload", "UploadAsync streams 64 MiB in 8 MiB parts without buffering using " + m, ct => TestLargeSequentialUploadAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "LargeConcurrentFileUpload", "UploadFileAsync uploads 64 MiB with four concurrent parts without buffering using " + m, ct => TestLargeConcurrentFileUploadAsync(mode, ct))
                });
        }
    }
}
