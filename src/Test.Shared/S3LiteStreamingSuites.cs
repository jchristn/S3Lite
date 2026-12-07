namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteStreamingDownloadTests;
    using static Test.Shared.S3LiteStreamingUploadTests;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Builds the Synthetic-Streaming suites.
    /// </summary>
    internal static class S3LiteStreamingSuites
    {
        internal static TestSuiteDescriptor BuildSyntheticStreamingSuite(RequestTransportMode mode, bool chunked = false)
        {
            string suiteId = (chunked ? "Synthetic-Chunked-Streaming-" : "Synthetic-Streaming-") + ModeId(mode);
            string modeLabel = ModeLabel(mode);

            return new TestSuiteDescriptor(
                suiteId,
                "Synthetic streaming upload and download behavior (" + modeLabel + (chunked ? ", chunked responses" : "") + ")",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "SignatureValidationRejectsWrongSecret", "The synthetic server rejects a request signed with the wrong secret key, proving signatures are verified, using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingSignatureValidationRejectsWrongSecretAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteStreamSeekableRoundTrip", "Object.WriteAsync(Stream) uploads a seekable stream with Content-Length and UNSIGNED-PAYLOAD using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingWriteSeekableRoundTripAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteStreamNonSeekable", "Object.WriteAsync(Stream) uploads a non-seekable stream without chunked encoding using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingWriteNonSeekableAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteStreamFromCurrentPosition", "Object.WriteAsync(Stream) uploads contentLength bytes from the stream's current position using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingWriteFromCurrentPositionAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteStreamPartialLength", "Object.WriteAsync(Stream) reads no more than contentLength bytes from a longer non-seekable stream using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingWritePartialLengthAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteStreamZeroLength", "Object.WriteAsync(Stream) with contentLength 0 stores an empty object using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingWriteZeroLengthAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteStreamShortSourceFails", "Object.WriteAsync(Stream) fails with EndOfStreamException when the stream is shorter than contentLength using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingWriteShortSourceFailsAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteStreamReplacesCallerPayloadHash", "Object.WriteAsync(Stream) replaces a caller-supplied x-amz-content-sha256 header with UNSIGNED-PAYLOAD using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingWriteReplacesCallerPayloadHashAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteStreamOverwrite", "Object.WriteAsync(Stream) overwrites an object written from a byte array using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingWriteOverwriteAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteStreamMissingBucket", "Object.WriteAsync(Stream) reports NoSuchBucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingWriteMissingBucketAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "WriteByteArrayOverloadsUnchanged", "Existing byte-array WriteAsync calls with null data still compile and resolve to the byte-array overload using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingByteArrayOverloadsUnchangedAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetStreamRoundTrip", "Object.GetStreamAsync returns the object body and metadata using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetStreamRoundTripAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetStreamIsReadOnlyForwardOnly", "S3ObjectStream rejects seeking and writing, and reads fail after disposal using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetStreamReadOnlyAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetStreamMissingObject", "Object.GetStreamAsync reports NoSuchKey and NoSuchBucket using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetStreamMissingAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetStreamRange", "Object.GetStreamAsync passes a Range header and returns the partial body using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetStreamRangeAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetStreamInvalidRange", "Object.GetStreamAsync reports InvalidRange (416) for an unsatisfiable range using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetStreamInvalidRangeAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetStreamVersionId", "Object.GetStreamAsync sends the versionId query parameter using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetStreamVersionIdAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetStreamSmallReadsMatch", "Object.GetStreamAsync returns identical bytes when read in small, irregular chunks using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetStreamSmallReadsAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetStreamEarlyDisposeReleasesConnection", "Disposing a partially-read S3ObjectStream releases the connection for later requests using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetStreamEarlyDisposeAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetToStreamRoundTrip", "Object.GetToStreamAsync appends the object at the destination's position and leaves it open using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetToStreamRoundTripAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetToStreamMissingObject", "Object.GetToStreamAsync reports NoSuchKey without writing to the destination using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetToStreamMissingAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetToStreamRange", "Object.GetToStreamAsync honors a Range header using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetToStreamRangeAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "GetToStreamDestinationFailure", "Object.GetToStreamAsync surfaces destination write failures using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingGetToStreamDestinationFailureAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "LargeUploadIsNotBuffered", "A 64 MB streamed upload completes without buffering the object in memory using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingLargeUploadAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "LargeGetStreamIsNotBuffered", "A 64 MB GetStreamAsync download completes without buffering the object in memory using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingLargeGetStreamAsync(mode, ct))),
                    new TestCaseDescriptor(suiteId, "LargeGetToStreamIsNotBuffered", "A 64 MB GetToStreamAsync download completes without buffering the object in memory using " + modeLabel, S3LiteSyntheticChunkedScope.Wrap(chunked, ct => TestStreamingLargeGetToStreamAsync(mode, ct)))
                });
        }
    }
}
