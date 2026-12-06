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
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteSyntheticConstants;
    using static Test.Shared.S3LiteSyntheticHarness;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Synthetic streaming upload tests.
    /// </summary>
    internal static class S3LiteStreamingUploadTests
    {
        internal static async Task TestStreamingSignatureValidationRejectsWrongSecretAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                // Positive control: correctly signed requests validate.
                int before = server.SignaturesValidated;
                await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertEqual(before + 1, server.SignaturesValidated, "validated signature count");

                // Negative control: a wrong secret key is rejected for byte-array and stream requests alike.
                client.WithSecretKey("not-the-right-secret");

                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct),
                    exception => AssertWebException(exception, 403, ErrorCode.SignatureDoesNotMatch.ToString())).ConfigureAwait(false);

                using (MemoryStream source = new MemoryStream(GetBytes("data")))
                {
                    await AssertThrowsAsync<WebException>(
                        () => client.Object.WriteAsync(SyntheticBucketName, GenerateObjectKey(), source, source.Length, token: ct),
                        exception => AssertWebException(exception, 403, ErrorCode.SignatureDoesNotMatch.ToString())).ConfigureAwait(false);
                }

                AssertNotNull(server.LastSignatureFailure, "signature failure reason");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingWriteSeekableRoundTripAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = S3LitePatternStream.ToArray(4096);
                int validatedBefore = server.SignaturesValidated;

                using (MemoryStream source = new MemoryStream(payload))
                {
                    await client.Object.WriteAsync(SyntheticBucketName, key, source, source.Length, "application/x-test", token: ct).ConfigureAwait(false);

                    AssertTrue(source.CanRead, "The caller's stream must not be disposed.");
                    AssertEqual((long)payload.Length, source.Position, "source stream position after upload");
                }

                AssertByteArraysEqual(payload, server.GetObjectData(SyntheticBucketName, key), "stored object");
                AssertEqual("application/x-test", server.GetObjectContentType(SyntheticBucketName, key), "stored content type");
                AssertEqual("UNSIGNED-PAYLOAD", server.LastRequestHeaders?["x-amz-content-sha256"], "x-amz-content-sha256 header");
                AssertEqual((long)payload.Length, server.LastRequestContentLength, "Content-Length header");
                AssertFalse(server.LastRequestChunked, "The upload must not use chunked transfer encoding.");
                AssertEqual(validatedBefore + 1, server.SignaturesValidated, "validated signature count");

                byte[] readBack = await client.Object.GetAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);
                AssertByteArraysEqual(payload, readBack, "object read back with GetAsync");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingWriteNonSeekableAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                int length = 250000;

                using (S3LitePatternStream source = new S3LitePatternStream(length))
                {
                    await client.Object.WriteAsync(SyntheticBucketName, key, source, length, token: ct).ConfigureAwait(false);
                }

                AssertByteArraysEqual(S3LitePatternStream.ToArray(length), server.GetObjectData(SyntheticBucketName, key), "stored object");
                AssertEqual((long)length, server.LastRequestContentLength, "Content-Length header");
                AssertFalse(server.LastRequestChunked, "A non-seekable upload must not fall back to chunked transfer encoding.");
                AssertEqual("application/octet-stream", server.GetObjectContentType(SyntheticBucketName, key), "default content type");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingWriteFromCurrentPositionAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = S3LitePatternStream.ToArray(100);

                using (MemoryStream source = new MemoryStream(payload))
                {
                    source.Position = 10;
                    await client.Object.WriteAsync(SyntheticBucketName, key, source, 20, token: ct).ConfigureAwait(false);
                    AssertEqual(30L, source.Position, "source position after a 20-byte upload starting at 10");
                }

                byte[] expected = new byte[20];
                Array.Copy(payload, 10, expected, 0, 20);
                AssertByteArraysEqual(expected, server.GetObjectData(SyntheticBucketName, key), "stored slice");
                AssertEqual(20L, server.LastRequestContentLength, "Content-Length header");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingWritePartialLengthAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = S3LitePatternStream.ToArray(1000);

                using (MemoryStream inner = new MemoryStream(payload))
                using (S3LiteNonSeekableStream source = new S3LiteNonSeekableStream(inner))
                {
                    await client.Object.WriteAsync(SyntheticBucketName, key, source, 600, token: ct).ConfigureAwait(false);

                    // S3Lite must stop at contentLength, leaving the rest of the stream for the caller.
                    AssertEqual(600L, inner.Position, "underlying stream position");
                    int next = source.ReadByte();
                    AssertEqual((int)payload[600], next, "next unread byte");
                }

                byte[] expected = new byte[600];
                Array.Copy(payload, 0, expected, 0, 600);
                AssertByteArraysEqual(expected, server.GetObjectData(SyntheticBucketName, key), "stored prefix");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingWriteZeroLengthAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();

                using (MemoryStream source = new MemoryStream(GetBytes("ignored")))
                {
                    await client.Object.WriteAsync(SyntheticBucketName, key, source, 0, "text/plain", token: ct).ConfigureAwait(false);
                    AssertEqual(0L, source.Position, "source position after a zero-length upload");
                }

                AssertTrue(server.ObjectExists(SyntheticBucketName, key), "The empty object should exist.");
                AssertEqual(0, server.GetObjectData(SyntheticBucketName, key).Length, "stored length");
                AssertEqual("UNSIGNED-PAYLOAD", server.LastRequestHeaders?["x-amz-content-sha256"], "x-amz-content-sha256 header");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingWriteShortSourceFailsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();

                using (MemoryStream source = new MemoryStream(S3LitePatternStream.ToArray(10)))
                {
                    await AssertThrowsAsync<Exception>(
                        () => client.Object.WriteAsync(SyntheticBucketName, key, source, 20, token: ct),
                        exception => AssertTrue(
                            ExceptionChainContains<EndOfStreamException>(exception),
                            "Expected an EndOfStreamException in the exception chain but found: " + exception)).ConfigureAwait(false);
                }

                AssertFalse(server.ObjectExists(SyntheticBucketName, key), "A truncated upload must not create the object.");

                // The client remains usable afterwards.
                byte[] hello = await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertEqual(SyntheticHelloContent, Encoding.UTF8.GetString(hello), "content after a failed upload");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingWriteReplacesCallerPayloadHashAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                NameValueCollection headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
                headers.Add("x-amz-content-sha256", "0000000000000000000000000000000000000000000000000000000000000000");

                using (MemoryStream source = new MemoryStream(GetBytes("payload")))
                {
                    await client.Object.WriteAsync(SyntheticBucketName, key, source, source.Length, "text/plain", headers: headers, token: ct).ConfigureAwait(false);
                }

                AssertEqual("UNSIGNED-PAYLOAD", server.LastRequestHeaders?["x-amz-content-sha256"], "x-amz-content-sha256 header");
                AssertEqual("payload", Encoding.UTF8.GetString(server.GetObjectData(SyntheticBucketName, key)), "stored content");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingWriteOverwriteAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                await client.Object.WriteAsync(SyntheticBucketName, key, GetBytes("original"), "text/plain", token: ct).ConfigureAwait(false);

                using (MemoryStream source = new MemoryStream(GetBytes("replacement content")))
                {
                    await client.Object.WriteAsync(SyntheticBucketName, key, source, source.Length, "text/markdown", token: ct).ConfigureAwait(false);
                }

                AssertEqual("replacement content", Encoding.UTF8.GetString(server.GetObjectData(SyntheticBucketName, key)), "overwritten content");
                AssertEqual("text/markdown", server.GetObjectContentType(SyntheticBucketName, key), "overwritten content type");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingWriteMissingBucketAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                using (MemoryStream source = new MemoryStream(GetBytes("payload")))
                {
                    await AssertThrowsAsync<WebException>(
                        () => client.Object.WriteAsync(SyntheticMissingBucketName, GenerateObjectKey(), source, source.Length, token: ct),
                        exception => AssertWebException(exception, 404, ErrorCode.NoSuchBucket.ToString())).ConfigureAwait(false);
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingByteArrayOverloadsUnchangedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                // These call shapes predate the Stream overload; they must keep compiling and binding to WriteAsync(byte[]).
                string keyOne = GenerateObjectKey();
                string keyTwo = GenerateObjectKey();

                await client.Object.WriteAsync(SyntheticBucketName, keyOne, null!).ConfigureAwait(false);
                await client.Object.WriteAsync(SyntheticBucketName, keyTwo, null!, "text/plain", null, null, ct).ConfigureAwait(false);

                AssertEqual(0, server.GetObjectData(SyntheticBucketName, keyOne).Length, "first stored length");
                AssertEqual(0, server.GetObjectData(SyntheticBucketName, keyTwo).Length, "second stored length");

                // The byte-array path still signs the payload hash rather than using UNSIGNED-PAYLOAD.
                AssertEqual(Constants.EmptySha256Hash, server.LastRequestHeaders?["x-amz-content-sha256"], "byte-array payload hash");

                // Likewise GetAsync(bucket, key, null) still binds to the versionId overload.
                byte[] data = await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, null).ConfigureAwait(false);
                AssertEqual(SyntheticHelloContent, Encoding.UTF8.GetString(data), "GetAsync with null versionId");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingLargeUploadAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedSinkBucket(SyntheticSinkBucketName);
                string expectedHash = PatternSha256(LargeStreamLength);

                // Warm up the connection and JIT so the measurement below reflects the transfer itself.
                using (S3LitePatternStream warmup = new S3LitePatternStream(1024))
                {
                    await client.Object.WriteAsync(SyntheticSinkBucketName, "warmup.bin", warmup, 1024, token: ct).ConfigureAwait(false);
                }

                long before = GC.GetTotalAllocatedBytes(true);

                using (S3LitePatternStream source = new S3LitePatternStream(LargeStreamLength))
                {
                    await client.Object.WriteAsync(SyntheticSinkBucketName, "large.bin", source, LargeStreamLength, token: ct).ConfigureAwait(false);
                }

                long allocated = GC.GetTotalAllocatedBytes(true) - before;

                AssertEqual(LargeStreamLength, server.LastSinkLength, "bytes received by the server");
                AssertEqual(expectedHash, server.LastSinkSha256, "SHA-256 of the bytes received by the server");
                AssertEqual(LargeStreamLength, server.LastRequestContentLength, "Content-Length header");
                AssertAllocatedLessThanQuarter(allocated, LargeStreamLength, "streamed upload");
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
