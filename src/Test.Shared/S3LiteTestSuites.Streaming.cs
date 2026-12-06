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

    public static partial class S3LiteTestSuites
    {
        private const string _SyntheticSinkBucketName = "synthetic-sink";
        private const string _SyntheticGeneratedKey = "generated/large.bin";
        private const long _LargeStreamLength = 64L * 1024 * 1024;
        private const long _SmallGeneratedLength = 300000;
        private const string _SyntheticSmallGeneratedKey = "generated/small.bin";

        private static TestSuiteDescriptor BuildSyntheticStreamingSuite(RequestTransportMode mode)
        {
            string suiteId = "Synthetic-Streaming-" + ModeId(mode);
            string modeLabel = ModeLabel(mode);

            return new TestSuiteDescriptor(
                suiteId,
                "Synthetic streaming upload and download behavior (" + modeLabel + ")",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "SignatureValidationRejectsWrongSecret", "The synthetic server rejects a request signed with the wrong secret key, proving signatures are verified, using " + modeLabel, ct => TestStreamingSignatureValidationRejectsWrongSecretAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "WriteStreamSeekableRoundTrip", "Object.WriteAsync(Stream) uploads a seekable stream with Content-Length and UNSIGNED-PAYLOAD using " + modeLabel, ct => TestStreamingWriteSeekableRoundTripAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "WriteStreamNonSeekable", "Object.WriteAsync(Stream) uploads a non-seekable stream without chunked encoding using " + modeLabel, ct => TestStreamingWriteNonSeekableAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "WriteStreamFromCurrentPosition", "Object.WriteAsync(Stream) uploads contentLength bytes from the stream's current position using " + modeLabel, ct => TestStreamingWriteFromCurrentPositionAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "WriteStreamPartialLength", "Object.WriteAsync(Stream) reads no more than contentLength bytes from a longer non-seekable stream using " + modeLabel, ct => TestStreamingWritePartialLengthAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "WriteStreamZeroLength", "Object.WriteAsync(Stream) with contentLength 0 stores an empty object using " + modeLabel, ct => TestStreamingWriteZeroLengthAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "WriteStreamShortSourceFails", "Object.WriteAsync(Stream) fails with EndOfStreamException when the stream is shorter than contentLength using " + modeLabel, ct => TestStreamingWriteShortSourceFailsAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "WriteStreamReplacesCallerPayloadHash", "Object.WriteAsync(Stream) replaces a caller-supplied x-amz-content-sha256 header with UNSIGNED-PAYLOAD using " + modeLabel, ct => TestStreamingWriteReplacesCallerPayloadHashAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "WriteStreamOverwrite", "Object.WriteAsync(Stream) overwrites an object written from a byte array using " + modeLabel, ct => TestStreamingWriteOverwriteAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "WriteStreamMissingBucket", "Object.WriteAsync(Stream) reports NoSuchBucket using " + modeLabel, ct => TestStreamingWriteMissingBucketAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "WriteByteArrayOverloadsUnchanged", "Existing byte-array WriteAsync calls with null data still compile and resolve to the byte-array overload using " + modeLabel, ct => TestStreamingByteArrayOverloadsUnchangedAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetStreamRoundTrip", "Object.GetStreamAsync returns the object body and metadata using " + modeLabel, ct => TestStreamingGetStreamRoundTripAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetStreamIsReadOnlyForwardOnly", "S3ObjectStream rejects seeking and writing, and reads fail after disposal using " + modeLabel, ct => TestStreamingGetStreamReadOnlyAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetStreamMissingObject", "Object.GetStreamAsync reports NoSuchKey and NoSuchBucket using " + modeLabel, ct => TestStreamingGetStreamMissingAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetStreamRange", "Object.GetStreamAsync passes a Range header and returns the partial body using " + modeLabel, ct => TestStreamingGetStreamRangeAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetStreamInvalidRange", "Object.GetStreamAsync reports InvalidRange (416) for an unsatisfiable range using " + modeLabel, ct => TestStreamingGetStreamInvalidRangeAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetStreamVersionId", "Object.GetStreamAsync sends the versionId query parameter using " + modeLabel, ct => TestStreamingGetStreamVersionIdAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetStreamSmallReadsMatch", "Object.GetStreamAsync returns identical bytes when read in small, irregular chunks using " + modeLabel, ct => TestStreamingGetStreamSmallReadsAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetStreamEarlyDisposeReleasesConnection", "Disposing a partially-read S3ObjectStream releases the connection for later requests using " + modeLabel, ct => TestStreamingGetStreamEarlyDisposeAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetToStreamRoundTrip", "Object.GetToStreamAsync appends the object at the destination's position and leaves it open using " + modeLabel, ct => TestStreamingGetToStreamRoundTripAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetToStreamMissingObject", "Object.GetToStreamAsync reports NoSuchKey without writing to the destination using " + modeLabel, ct => TestStreamingGetToStreamMissingAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetToStreamRange", "Object.GetToStreamAsync honors a Range header using " + modeLabel, ct => TestStreamingGetToStreamRangeAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "GetToStreamDestinationFailure", "Object.GetToStreamAsync surfaces destination write failures using " + modeLabel, ct => TestStreamingGetToStreamDestinationFailureAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "LargeUploadIsNotBuffered", "A 64 MB streamed upload completes without buffering the object in memory using " + modeLabel, ct => TestStreamingLargeUploadAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "LargeGetStreamIsNotBuffered", "A 64 MB GetStreamAsync download completes without buffering the object in memory using " + modeLabel, ct => TestStreamingLargeGetStreamAsync(mode, ct)),
                    new TestCaseDescriptor(suiteId, "LargeGetToStreamIsNotBuffered", "A 64 MB GetToStreamAsync download completes without buffering the object in memory using " + modeLabel, ct => TestStreamingLargeGetToStreamAsync(mode, ct))
                });
        }

        #region Synthetic-Streaming-Tests

        private static async Task TestStreamingSignatureValidationRejectsWrongSecretAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                // Positive control: correctly signed requests validate.
                int before = server.SignaturesValidated;
                await client.Object.GetAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertEqual(before + 1, server.SignaturesValidated, "validated signature count");

                // Negative control: a wrong secret key is rejected for byte-array and stream requests alike.
                client.WithSecretKey("not-the-right-secret");

                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct),
                    exception => AssertWebException(exception, 403, ErrorCode.SignatureDoesNotMatch.ToString())).ConfigureAwait(false);

                using (MemoryStream source = new MemoryStream(GetBytes("data")))
                {
                    await AssertThrowsAsync<WebException>(
                        () => client.Object.WriteAsync(_SyntheticBucketName, GenerateObjectKey(), source, source.Length, token: ct),
                        exception => AssertWebException(exception, 403, ErrorCode.SignatureDoesNotMatch.ToString())).ConfigureAwait(false);
                }

                AssertNotNull(server.LastSignatureFailure, "signature failure reason");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingWriteSeekableRoundTripAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = S3LitePatternStream.ToArray(4096);
                int validatedBefore = server.SignaturesValidated;

                using (MemoryStream source = new MemoryStream(payload))
                {
                    await client.Object.WriteAsync(_SyntheticBucketName, key, source, source.Length, "application/x-test", token: ct).ConfigureAwait(false);

                    AssertTrue(source.CanRead, "The caller's stream must not be disposed.");
                    AssertEqual((long)payload.Length, source.Position, "source stream position after upload");
                }

                AssertByteArraysEqual(payload, server.GetObjectData(_SyntheticBucketName, key), "stored object");
                AssertEqual("application/x-test", server.GetObjectContentType(_SyntheticBucketName, key), "stored content type");
                AssertEqual("UNSIGNED-PAYLOAD", server.LastRequestHeaders?["x-amz-content-sha256"], "x-amz-content-sha256 header");
                AssertEqual((long)payload.Length, server.LastRequestContentLength, "Content-Length header");
                AssertFalse(server.LastRequestChunked, "The upload must not use chunked transfer encoding.");
                AssertEqual(validatedBefore + 1, server.SignaturesValidated, "validated signature count");

                byte[] readBack = await client.Object.GetAsync(_SyntheticBucketName, key, token: ct).ConfigureAwait(false);
                AssertByteArraysEqual(payload, readBack, "object read back with GetAsync");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingWriteNonSeekableAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                int length = 250000;

                using (S3LitePatternStream source = new S3LitePatternStream(length))
                {
                    await client.Object.WriteAsync(_SyntheticBucketName, key, source, length, token: ct).ConfigureAwait(false);
                }

                AssertByteArraysEqual(S3LitePatternStream.ToArray(length), server.GetObjectData(_SyntheticBucketName, key), "stored object");
                AssertEqual((long)length, server.LastRequestContentLength, "Content-Length header");
                AssertFalse(server.LastRequestChunked, "A non-seekable upload must not fall back to chunked transfer encoding.");
                AssertEqual("application/octet-stream", server.GetObjectContentType(_SyntheticBucketName, key), "default content type");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingWriteFromCurrentPositionAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = S3LitePatternStream.ToArray(100);

                using (MemoryStream source = new MemoryStream(payload))
                {
                    source.Position = 10;
                    await client.Object.WriteAsync(_SyntheticBucketName, key, source, 20, token: ct).ConfigureAwait(false);
                    AssertEqual(30L, source.Position, "source position after a 20-byte upload starting at 10");
                }

                byte[] expected = new byte[20];
                Array.Copy(payload, 10, expected, 0, 20);
                AssertByteArraysEqual(expected, server.GetObjectData(_SyntheticBucketName, key), "stored slice");
                AssertEqual(20L, server.LastRequestContentLength, "Content-Length header");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingWritePartialLengthAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = S3LitePatternStream.ToArray(1000);

                using (MemoryStream inner = new MemoryStream(payload))
                using (S3LiteNonSeekableStream source = new S3LiteNonSeekableStream(inner))
                {
                    await client.Object.WriteAsync(_SyntheticBucketName, key, source, 600, token: ct).ConfigureAwait(false);

                    // S3Lite must stop at contentLength, leaving the rest of the stream for the caller.
                    AssertEqual(600L, inner.Position, "underlying stream position");
                    int next = source.ReadByte();
                    AssertEqual((int)payload[600], next, "next unread byte");
                }

                byte[] expected = new byte[600];
                Array.Copy(payload, 0, expected, 0, 600);
                AssertByteArraysEqual(expected, server.GetObjectData(_SyntheticBucketName, key), "stored prefix");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingWriteZeroLengthAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();

                using (MemoryStream source = new MemoryStream(GetBytes("ignored")))
                {
                    await client.Object.WriteAsync(_SyntheticBucketName, key, source, 0, "text/plain", token: ct).ConfigureAwait(false);
                    AssertEqual(0L, source.Position, "source position after a zero-length upload");
                }

                AssertTrue(server.ObjectExists(_SyntheticBucketName, key), "The empty object should exist.");
                AssertEqual(0, server.GetObjectData(_SyntheticBucketName, key).Length, "stored length");
                AssertEqual("UNSIGNED-PAYLOAD", server.LastRequestHeaders?["x-amz-content-sha256"], "x-amz-content-sha256 header");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingWriteShortSourceFailsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();

                using (MemoryStream source = new MemoryStream(S3LitePatternStream.ToArray(10)))
                {
                    await AssertThrowsAsync<Exception>(
                        () => client.Object.WriteAsync(_SyntheticBucketName, key, source, 20, token: ct),
                        exception => AssertTrue(
                            ExceptionChainContains<EndOfStreamException>(exception),
                            "Expected an EndOfStreamException in the exception chain but found: " + exception)).ConfigureAwait(false);
                }

                AssertFalse(server.ObjectExists(_SyntheticBucketName, key), "A truncated upload must not create the object.");

                // The client remains usable afterwards.
                byte[] hello = await client.Object.GetAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertEqual(_SyntheticHelloContent, Encoding.UTF8.GetString(hello), "content after a failed upload");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingWriteReplacesCallerPayloadHashAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                NameValueCollection headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
                headers.Add("x-amz-content-sha256", "0000000000000000000000000000000000000000000000000000000000000000");

                using (MemoryStream source = new MemoryStream(GetBytes("payload")))
                {
                    await client.Object.WriteAsync(_SyntheticBucketName, key, source, source.Length, "text/plain", headers: headers, token: ct).ConfigureAwait(false);
                }

                AssertEqual("UNSIGNED-PAYLOAD", server.LastRequestHeaders?["x-amz-content-sha256"], "x-amz-content-sha256 header");
                AssertEqual("payload", Encoding.UTF8.GetString(server.GetObjectData(_SyntheticBucketName, key)), "stored content");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingWriteOverwriteAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                await client.Object.WriteAsync(_SyntheticBucketName, key, GetBytes("original"), "text/plain", token: ct).ConfigureAwait(false);

                using (MemoryStream source = new MemoryStream(GetBytes("replacement content")))
                {
                    await client.Object.WriteAsync(_SyntheticBucketName, key, source, source.Length, "text/markdown", token: ct).ConfigureAwait(false);
                }

                AssertEqual("replacement content", Encoding.UTF8.GetString(server.GetObjectData(_SyntheticBucketName, key)), "overwritten content");
                AssertEqual("text/markdown", server.GetObjectContentType(_SyntheticBucketName, key), "overwritten content type");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingWriteMissingBucketAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                using (MemoryStream source = new MemoryStream(GetBytes("payload")))
                {
                    await AssertThrowsAsync<WebException>(
                        () => client.Object.WriteAsync(_SyntheticMissingBucketName, GenerateObjectKey(), source, source.Length, token: ct),
                        exception => AssertWebException(exception, 404, ErrorCode.NoSuchBucket.ToString())).ConfigureAwait(false);
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingByteArrayOverloadsUnchangedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                // These call shapes predate the Stream overload; they must keep compiling and binding to WriteAsync(byte[]).
                string keyOne = GenerateObjectKey();
                string keyTwo = GenerateObjectKey();

                await client.Object.WriteAsync(_SyntheticBucketName, keyOne, null).ConfigureAwait(false);
                await client.Object.WriteAsync(_SyntheticBucketName, keyTwo, null, "text/plain", null, null, ct).ConfigureAwait(false);

                AssertEqual(0, server.GetObjectData(_SyntheticBucketName, keyOne).Length, "first stored length");
                AssertEqual(0, server.GetObjectData(_SyntheticBucketName, keyTwo).Length, "second stored length");

                // The byte-array path still signs the payload hash rather than using UNSIGNED-PAYLOAD.
                AssertEqual(Constants.EmptySha256Hash, server.LastRequestHeaders?["x-amz-content-sha256"], "byte-array payload hash");

                // Likewise GetAsync(bucket, key, null) still binds to the versionId overload.
                byte[] data = await client.Object.GetAsync(_SyntheticBucketName, _SyntheticHelloKey, null).ConfigureAwait(false);
                AssertEqual(_SyntheticHelloContent, Encoding.UTF8.GetString(data), "GetAsync with null versionId");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetStreamRoundTripAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                byte[] expected = GetBytes(_SyntheticHelloContent);

                using (S3ObjectStream stream = await client.Object.GetStreamAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct).ConfigureAwait(false))
                {
                    AssertEqual(_SyntheticBucketName, stream.Bucket, "bucket");
                    AssertEqual(_SyntheticHelloKey, stream.Key, "key");
                    AssertEqual((long)expected.Length, stream.ContentLength ?? -1, "content length");
                    AssertEqual((long)expected.Length, stream.Length, "stream length");
                    AssertEqual("text/plain", stream.ContentType, "content type");
                    AssertTrue(!String.IsNullOrEmpty(stream.ETag), "ETag should be populated.");
                    AssertTrue(stream.LastModified != null, "LastModified should be populated from x-amz-meta-s3b-last-modified.");
                    AssertEqual(server.Region, stream.Headers.Get("x-amz-bucket-region"), "response headers");
                    AssertEqual(0L, stream.BytesRead, "bytes read before reading");
                    AssertTrue(stream.CanRead, "CanRead before disposal");

                    using (MemoryStream copy = new MemoryStream())
                    {
                        await stream.CopyToAsync(copy, 7, ct).ConfigureAwait(false);
                        AssertByteArraysEqual(expected, copy.ToArray(), "streamed body");
                    }

                    AssertEqual((long)expected.Length, stream.BytesRead, "bytes read after reading");
                    AssertEqual((long)expected.Length, stream.Position, "position after reading");
                    AssertEqual(0, await stream.ReadAsync(new byte[16], 0, 16, ct).ConfigureAwait(false), "read at end of object");
                }

                ObjectMetadata metadata = await client.Object.GetMetadataAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertEqual(expected.Length, (int)metadata.Size, "metadata size matches stream length");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetStreamReadOnlyAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                S3ObjectStream stream = await client.Object.GetStreamAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct).ConfigureAwait(false);

                AssertFalse(stream.CanSeek, "CanSeek");
                AssertFalse(stream.CanWrite, "CanWrite");
                AssertThrows<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
                AssertThrows<NotSupportedException>(() => stream.Position = 0);
                AssertThrows<NotSupportedException>(() => stream.SetLength(1));
                AssertThrows<NotSupportedException>(() => stream.Write(new byte[1], 0, 1));
                stream.Flush();

                byte[] buffer = new byte[5];
                int read = stream.Read(buffer, 0, buffer.Length);
                AssertEqual("Hello", Encoding.UTF8.GetString(buffer, 0, read), "synchronous read");

                stream.Dispose();
                stream.Dispose();

                AssertFalse(stream.CanRead, "CanRead after disposal");
                AssertThrows<ObjectDisposedException>(() => stream.Read(buffer, 0, buffer.Length));
                await AssertThrowsAsync<ObjectDisposedException>(() => stream.ReadAsync(buffer, 0, buffer.Length, ct)).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetStreamMissingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetStreamAsync(_SyntheticBucketName, _SyntheticMissingObjectKey, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchKey.ToString(), _SyntheticMissingObjectKey)).ConfigureAwait(false);

                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetStreamAsync(_SyntheticMissingBucketName, _SyntheticHelloKey, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchBucket.ToString())).ConfigureAwait(false);

                // Error responses release their connections: subsequent requests still succeed.
                using (S3ObjectStream stream = await client.Object.GetStreamAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct).ConfigureAwait(false))
                using (StreamReader reader = new StreamReader(stream))
                {
                    AssertEqual(_SyntheticHelloContent, await reader.ReadToEndAsync().ConfigureAwait(false), "content after errors");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetStreamRangeAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                NameValueCollection headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
                headers.Add("Range", "bytes=6-9");

                using (S3ObjectStream stream = await client.Object.GetStreamAsync(_SyntheticBucketName, _SyntheticHelloKey, headers: headers, token: ct).ConfigureAwait(false))
                using (StreamReader reader = new StreamReader(stream))
                {
                    AssertEqual(4L, stream.ContentLength ?? -1, "partial content length");
                    AssertEqual("from", await reader.ReadToEndAsync().ConfigureAwait(false), "partial content");
                }

                AssertEqual("bytes=6-9", server.LastRequestHeaders?["Range"], "Range header received");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetStreamInvalidRangeAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                NameValueCollection headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
                headers.Add("Range", "bytes=5000-6000");

                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetStreamAsync(_SyntheticBucketName, _SyntheticHelloKey, headers: headers, token: ct),
                    exception => AssertWebException(exception, 416, ErrorCode.InvalidRange.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetStreamVersionIdAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                using (S3ObjectStream stream = await client.Object.GetStreamAsync(_SyntheticBucketName, _SyntheticHelloKey, "version-42", token: ct).ConfigureAwait(false))
                {
                    AssertEqual("/" + _SyntheticBucketName + "/" + _SyntheticHelloKey + "?versionId=version-42", server.LastRawPathAndQuery, "request path and query");
                }

                using (S3LiteHashingWriteStream destination = new S3LiteHashingWriteStream())
                {
                    await client.Object.GetToStreamAsync(_SyntheticBucketName, _SyntheticHelloKey, destination, "version-43", token: ct).ConfigureAwait(false);
                    AssertEqual("/" + _SyntheticBucketName + "/" + _SyntheticHelloKey + "?versionId=version-43", server.LastRawPathAndQuery, "GetToStreamAsync path and query");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetStreamSmallReadsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(_SyntheticBucketName, _SyntheticSmallGeneratedKey, _SmallGeneratedLength);
                byte[] expected = S3LitePatternStream.ToArray((int)_SmallGeneratedLength);
                byte[] actual = new byte[expected.Length];
                int[] chunkSizes = new int[] { 1, 7, 4096, 13, 65537, 3 };
                int offset = 0;
                int chunk = 0;

                using (S3ObjectStream stream = await client.Object.GetStreamAsync(_SyntheticBucketName, _SyntheticSmallGeneratedKey, token: ct).ConfigureAwait(false))
                {
                    while (true)
                    {
                        int size = Math.Min(chunkSizes[chunk % chunkSizes.Length], actual.Length - offset);
                        if (size == 0) break;
                        int read = (chunk % 2 == 0)
                            ? await stream.ReadAsync(actual, offset, size, ct).ConfigureAwait(false)
                            : stream.Read(actual, offset, size);
                        if (read == 0) break;
                        offset += read;
                        chunk++;
                    }

                    AssertEqual(0, stream.Read(new byte[1], 0, 1), "read past the end");
                    AssertEqual((long)expected.Length, stream.BytesRead, "bytes read");
                }

                AssertEqual(expected.Length, offset, "total bytes read");
                AssertByteArraysEqual(expected, actual, "chunked read content");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetStreamEarlyDisposeAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(_SyntheticBucketName, _SyntheticGeneratedKey, _LargeStreamLength);

                for (int i = 0; i < 3; i++)
                {
                    using (S3ObjectStream stream = await client.Object.GetStreamAsync(_SyntheticBucketName, _SyntheticGeneratedKey, token: ct).ConfigureAwait(false))
                    {
                        byte[] buffer = new byte[1024];
                        int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                        AssertTrue(read > 0, "Some data should be read before disposing.");
                        AssertEqual((int)S3LitePatternStream.ByteAt(0), (int)buffer[0], "first byte");
                    }
                }

                byte[] hello = await client.Object.GetAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertEqual(_SyntheticHelloContent, Encoding.UTF8.GetString(hello), "content after early disposal");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetToStreamRoundTripAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                byte[] prefix = GetBytes("prefix:");
                byte[] body = GetBytes(_SyntheticHelloContent);

                using (MemoryStream destination = new MemoryStream())
                {
                    destination.Write(prefix, 0, prefix.Length);

                    long written = await client.Object.GetToStreamAsync(_SyntheticBucketName, _SyntheticHelloKey, destination, token: ct).ConfigureAwait(false);

                    AssertEqual((long)body.Length, written, "bytes written");
                    AssertTrue(destination.CanWrite, "The destination stream must not be disposed.");

                    byte[] expected = prefix.Concat(body).ToArray();
                    AssertByteArraysEqual(expected, destination.ToArray(), "destination content");
                }

                server.SeedGeneratedObject(_SyntheticBucketName, _SyntheticSmallGeneratedKey, _SmallGeneratedLength);

                using (MemoryStream destination = new MemoryStream())
                {
                    long written = await client.Object.GetToStreamAsync(_SyntheticBucketName, _SyntheticSmallGeneratedKey, destination, token: ct).ConfigureAwait(false);
                    AssertEqual(_SmallGeneratedLength, written, "generated bytes written");
                    AssertByteArraysEqual(S3LitePatternStream.ToArray((int)_SmallGeneratedLength), destination.ToArray(), "generated content");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetToStreamMissingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                using (MemoryStream destination = new MemoryStream())
                {
                    await AssertThrowsAsync<WebException>(
                        () => client.Object.GetToStreamAsync(_SyntheticBucketName, _SyntheticMissingObjectKey, destination, token: ct),
                        exception => AssertWebException(exception, 404, ErrorCode.NoSuchKey.ToString())).ConfigureAwait(false);

                    AssertEqual(0L, destination.Length, "destination length after a failed download");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetToStreamRangeAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(_SyntheticBucketName, _SyntheticSmallGeneratedKey, _SmallGeneratedLength);

                NameValueCollection headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
                headers.Add("Range", "bytes=100000-");

                using (MemoryStream destination = new MemoryStream())
                {
                    long written = await client.Object.GetToStreamAsync(_SyntheticBucketName, _SyntheticSmallGeneratedKey, destination, headers: headers, token: ct).ConfigureAwait(false);
                    AssertEqual(_SmallGeneratedLength - 100000, written, "ranged bytes written");

                    byte[] expected = new byte[(int)(_SmallGeneratedLength - 100000)];
                    S3LitePatternStream.Fill(expected, 0, expected.Length, 100000);
                    AssertByteArraysEqual(expected, destination.ToArray(), "ranged content");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingGetToStreamDestinationFailureAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteFailingWriteStream destination = new S3LiteFailingWriteStream())
                {
                    await AssertThrowsAsync<IOException>(
                        () => client.Object.GetToStreamAsync(_SyntheticBucketName, _SyntheticHelloKey, destination, token: ct)).ConfigureAwait(false);
                }

                byte[] hello = await client.Object.GetAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertEqual(_SyntheticHelloContent, Encoding.UTF8.GetString(hello), "content after a destination failure");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingLargeUploadAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedSinkBucket(_SyntheticSinkBucketName);
                string expectedHash = PatternSha256(_LargeStreamLength);

                // Warm up the connection and JIT so the measurement below reflects the transfer itself.
                using (S3LitePatternStream warmup = new S3LitePatternStream(1024))
                {
                    await client.Object.WriteAsync(_SyntheticSinkBucketName, "warmup.bin", warmup, 1024, token: ct).ConfigureAwait(false);
                }

                long before = GC.GetTotalAllocatedBytes(true);

                using (S3LitePatternStream source = new S3LitePatternStream(_LargeStreamLength))
                {
                    await client.Object.WriteAsync(_SyntheticSinkBucketName, "large.bin", source, _LargeStreamLength, token: ct).ConfigureAwait(false);
                }

                long allocated = GC.GetTotalAllocatedBytes(true) - before;

                AssertEqual(_LargeStreamLength, server.LastSinkLength, "bytes received by the server");
                AssertEqual(expectedHash, server.LastSinkSha256, "SHA-256 of the bytes received by the server");
                AssertEqual(_LargeStreamLength, server.LastRequestContentLength, "Content-Length header");
                AssertAllocatedLessThanQuarter(allocated, _LargeStreamLength, "streamed upload");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingLargeGetStreamAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(_SyntheticBucketName, _SyntheticGeneratedKey, _LargeStreamLength);
                string expectedHash = PatternSha256(_LargeStreamLength);
                byte[] buffer = new byte[81920];

                await client.Object.GetAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct).ConfigureAwait(false);

                long before = GC.GetTotalAllocatedBytes(true);
                long total = 0;
                string actualHash;

                using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                using (S3ObjectStream stream = await client.Object.GetStreamAsync(_SyntheticBucketName, _SyntheticGeneratedKey, token: ct).ConfigureAwait(false))
                {
                    AssertEqual(_LargeStreamLength, stream.ContentLength ?? -1, "content length");

                    while (true)
                    {
                        int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                        if (read <= 0) break;
                        hash.AppendData(buffer, 0, read);
                        total += read;
                    }

                    actualHash = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                }

                long allocated = GC.GetTotalAllocatedBytes(true) - before;

                AssertEqual(_LargeStreamLength, total, "bytes read");
                AssertEqual(expectedHash, actualHash, "SHA-256 of the bytes read");
                AssertAllocatedLessThanQuarter(allocated, _LargeStreamLength, "GetStreamAsync download");
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task TestStreamingLargeGetToStreamAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(_SyntheticBucketName, _SyntheticGeneratedKey, _LargeStreamLength);
                string expectedHash = PatternSha256(_LargeStreamLength);

                await client.Object.GetAsync(_SyntheticBucketName, _SyntheticHelloKey, token: ct).ConfigureAwait(false);

                using (S3LiteHashingWriteStream destination = new S3LiteHashingWriteStream())
                {
                    long before = GC.GetTotalAllocatedBytes(true);
                    long written = await client.Object.GetToStreamAsync(_SyntheticBucketName, _SyntheticGeneratedKey, destination, token: ct).ConfigureAwait(false);
                    long allocated = GC.GetTotalAllocatedBytes(true) - before;

                    AssertEqual(_LargeStreamLength, written, "bytes written");
                    AssertEqual(_LargeStreamLength, destination.Written, "bytes received by the destination");
                    AssertEqual(expectedHash, destination.Sha256, "SHA-256 of the bytes written");
                    AssertAllocatedLessThanQuarter(allocated, _LargeStreamLength, "GetToStreamAsync download");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        #endregion

        #region Guard-and-Internal-Tests

        private static async Task TestObjectStreamGuardClausesAsync()
        {
            S3Client client = new S3Client();

            using (MemoryStream readable = new MemoryStream(new byte[4]))
            using (S3LiteHashingWriteStream unreadable = new S3LiteHashingWriteStream())
            using (MemoryStream unwritable = new MemoryStream(new byte[4], false))
            {
                // WriteAsync(Stream): null bucket/key/data, unreadable stream, negative length.
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.WriteAsync(null, "key", readable, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.WriteAsync("bucket", null, readable, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.WriteAsync("bucket", "key", (Stream)null!, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentException>(() => client.Object.WriteAsync("bucket", "key", unreadable, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => client.Object.WriteAsync("bucket", "key", readable, -1)).ConfigureAwait(false);

                // GetStreamAsync: null bucket/key.
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetStreamAsync(null, "key")).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetStreamAsync("bucket", null)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetStreamAsync(String.Empty, "key")).ConfigureAwait(false);

                // GetToStreamAsync: null bucket/key/destination, unwritable destination.
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetToStreamAsync(null, "key", readable)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetToStreamAsync("bucket", null, readable)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetToStreamAsync("bucket", "key", null!)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentException>(() => client.Object.GetToStreamAsync("bucket", "key", unwritable)).ConfigureAwait(false);

                AssertEqual(0L, readable.Position, "Guard failures must not read from the caller's stream.");
            }
        }

        private static Task TestBoundedReadStreamBehaviorAsync()
        {
            byte[] data = S3LitePatternStream.ToArray(100);

            // Constructor guards.
            AssertThrows<ArgumentNullException>(() => new BoundedReadStream(null!, 1));
            AssertThrows<ArgumentOutOfRangeException>(() => new BoundedReadStream(new MemoryStream(data), -1));
            AssertThrows<ArgumentException>(() => new BoundedReadStream(new S3LiteHashingWriteStream(), 1));

            // Seekable source: exposes exactly the requested window from the current position.
            using (MemoryStream inner = new MemoryStream(data))
            {
                inner.Position = 40;

                using (BoundedReadStream bounded = new BoundedReadStream(inner, 25))
                {
                    AssertTrue(bounded.CanRead, "CanRead");
                    AssertTrue(bounded.CanSeek, "CanSeek is reported so the HTTP layer can compute Content-Length");
                    AssertFalse(bounded.CanWrite, "CanWrite");
                    AssertEqual(25L, bounded.Length, "Length");
                    AssertEqual(0L, bounded.Position, "initial Position");

                    // Setting the current position is a no-op (the HTTP layer resets to 0 before sending).
                    bounded.Position = 0;

                    byte[] buffer = new byte[100];
                    int first = bounded.Read(buffer, 0, 10);
                    int second = bounded.Read(buffer, 10, 100 - 10);
                    AssertEqual(10, first, "first read");
                    AssertEqual(15, second, "second read is capped at the window");
                    AssertEqual(0, bounded.Read(buffer, 0, 10), "read at the end of the window");
                    AssertEqual(65L, inner.Position, "underlying stream is not read past the window");

                    byte[] expected = new byte[25];
                    Array.Copy(data, 40, expected, 0, 25);
                    AssertByteArraysEqual(expected, buffer.Take(25).ToArray(), "window content");

                    // A seekable source can be rewound within the window (HTTP retries).
                    bounded.Position = 5;
                    AssertEqual(45L, inner.Position, "underlying position after rewind");
                    AssertEqual(20L, bounded.Seek(15, SeekOrigin.Current), "Seek from current");
                    AssertEqual(25L, bounded.Seek(0, SeekOrigin.End), "Seek from end");
                    AssertThrows<ArgumentOutOfRangeException>(() => bounded.Position = 26);
                    AssertThrows<ArgumentOutOfRangeException>(() => bounded.Seek(-1, SeekOrigin.Begin));

                    AssertThrows<NotSupportedException>(() => bounded.Write(buffer, 0, 1));
                    AssertThrows<NotSupportedException>(() => bounded.SetLength(1));
                    bounded.Flush();

                    AssertThrows<ArgumentNullException>(() => bounded.Read(null!, 0, 1));
                    AssertThrows<ArgumentOutOfRangeException>(() => bounded.Read(buffer, -1, 1));
                    AssertThrows<ArgumentOutOfRangeException>(() => bounded.Read(buffer, 0, -1));
                    AssertThrows<ArgumentException>(() => bounded.Read(buffer, 95, 10));
                }

                // Disposing the window leaves the caller's stream open.
                AssertTrue(inner.CanRead, "underlying stream remains open");
            }

            // Non-seekable source: cannot be repositioned, and a short source raises EndOfStreamException.
            using (S3LiteNonSeekableStream inner = new S3LiteNonSeekableStream(new MemoryStream(data, 0, 10)))
            using (BoundedReadStream bounded = new BoundedReadStream(inner, 20))
            {
                byte[] buffer = new byte[64];
                AssertEqual(10, bounded.Read(buffer, 0, 64), "available bytes");
                AssertThrows<NotSupportedException>(() => bounded.Position = 0);
                AssertThrows<EndOfStreamException>(() => bounded.Read(buffer, 0, 64));
            }

            // Zero-length window never touches the source.
            using (MemoryStream inner = new MemoryStream(data))
            using (BoundedReadStream bounded = new BoundedReadStream(inner, 0))
            {
                AssertEqual(0, bounded.Read(new byte[8], 0, 8), "zero-length read");
                AssertEqual(0L, inner.Position, "source untouched");
            }

            // Disposed window rejects reads.
            BoundedReadStream disposed = new BoundedReadStream(new MemoryStream(data), 10);
            disposed.Dispose();
            AssertFalse(disposed.CanRead, "CanRead after disposal");
            AssertThrows<ObjectDisposedException>(() => disposed.Read(new byte[1], 0, 1));

            return Task.CompletedTask;
        }

        private static async Task TestBoundedReadStreamAsyncReadsAsync()
        {
            byte[] data = S3LitePatternStream.ToArray(50);

            using (MemoryStream inner = new MemoryStream(data))
            using (BoundedReadStream bounded = new BoundedReadStream(inner, 30))
            {
                byte[] buffer = new byte[64];
                int first = await bounded.ReadAsync(buffer, 0, 20, CancellationToken.None).ConfigureAwait(false);
                int second = await bounded.ReadAsync(buffer.AsMemory(20, 44), CancellationToken.None).ConfigureAwait(false);
                int third = await bounded.ReadAsync(buffer, 0, 10, CancellationToken.None).ConfigureAwait(false);

                AssertEqual(20, first, "first async read");
                AssertEqual(10, second, "memory read capped at the window");
                AssertEqual(0, third, "async read at the end of the window");
                AssertByteArraysEqual(data.Take(30).ToArray(), buffer.Take(30).ToArray(), "async window content");
            }

            using (S3LiteNonSeekableStream inner = new S3LiteNonSeekableStream(new MemoryStream(data, 0, 5)))
            using (BoundedReadStream bounded = new BoundedReadStream(inner, 6))
            {
                byte[] buffer = new byte[8];
                AssertEqual(5, await bounded.ReadAsync(buffer, 0, 8, CancellationToken.None).ConfigureAwait(false), "available bytes");
                await AssertThrowsAsync<EndOfStreamException>(() => bounded.ReadAsync(buffer, 0, 8, CancellationToken.None)).ConfigureAwait(false);
                await AssertThrowsAsync<EndOfStreamException>(async () => await bounded.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false)).ConfigureAwait(false);
            }
        }

        private static Task TestTryParseLastModifiedAsync()
        {
            DateTime parsed;

            AssertFalse(Helpers.TryParseLastModified(null!, out parsed), "null headers");
            AssertFalse(Helpers.TryParseLastModified(new NameValueCollection(), out parsed), "missing header");

            NameValueCollection malformed = new NameValueCollection();
            malformed.Add("x-amz-meta-s3b-last-modified", "not a date");
            AssertFalse(Helpers.TryParseLastModified(malformed, out parsed), "malformed header does not throw");

            DateTime expected = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            NameValueCollection valid = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
            valid.Add("X-Amz-Meta-S3b-Last-Modified", expected.ToString("o"));
            AssertTrue(Helpers.TryParseLastModified(valid, out parsed), "valid header");
            AssertEqual(expected.ToString("o"), parsed.ToUniversalTime().ToString("o"), "parsed timestamp");

            return Task.CompletedTask;
        }

        private static async Task TestBuildRestResponseStreamGuardsAsync()
        {
            S3Client client = new S3Client();

            using (RestWrapper.RestRequest request = client.Executor.BuildRestRequest(HttpMethod.Put, "http://127.0.0.1:9/bucket/key"))
            {
                await AssertThrowsAsync<ArgumentNullException>(() => client.Executor.BuildRestResponse(request, (Stream)null!, 1)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => client.Executor.BuildRestResponse(request, new MemoryStream(), -1)).ConfigureAwait(false);
            }

            AssertEqual("UNSIGNED-PAYLOAD", Constants.UnsignedPayload, "unsigned payload literal");
        }

        #endregion

        #region Helpers

        private static string PatternSha256(long length)
        {
            byte[] buffer = new byte[81920];
            long position = 0;

            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                while (position < length)
                {
                    int chunk = (int)Math.Min(buffer.Length, length - position);
                    S3LitePatternStream.Fill(buffer, 0, chunk, position);
                    hash.AppendData(buffer, 0, chunk);
                    position += chunk;
                }

                return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }
        }

        private static void AssertAllocatedLessThanQuarter(long allocated, long objectLength, string label)
        {
            // A buffering implementation allocates at least the object size (64 MB); a streaming one allocates
            // only transport buffers.  Allocation is process-wide, so the in-process synthetic server counts too.
            long limit = objectLength / 4;
            AssertTrue(
                allocated < limit,
                "Expected the " + label + " of " + objectLength.ToString() + " bytes to allocate less than " + limit.ToString()
                + " bytes, but it allocated " + allocated.ToString() + " bytes; the object appears to be buffered in memory.");
        }

        private static bool ExceptionChainContains<TException>(Exception exception) where TException : Exception
        {
            Exception? current = exception;

            while (current != null)
            {
                if (current is TException) return true;

                if (current is AggregateException aggregate)
                {
                    foreach (Exception inner in aggregate.InnerExceptions)
                    {
                        if (ExceptionChainContains<TException>(inner)) return true;
                    }
                }

                current = current.InnerException;
            }

            return false;
        }

        #endregion
    }
}
