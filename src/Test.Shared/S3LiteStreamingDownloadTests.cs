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
    /// Synthetic streaming download tests.
    /// </summary>
    internal static class S3LiteStreamingDownloadTests
    {
        internal static async Task TestStreamingGetStreamRoundTripAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                byte[] expected = GetBytes(SyntheticHelloContent);

                using (S3ObjectStream stream = await client.Object.GetStreamAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false))
                {
                    AssertEqual(SyntheticBucketName, stream.Bucket, "bucket");
                    AssertEqual(SyntheticHelloKey, stream.Key, "key");
                    AssertContentLength(server, (long)expected.Length, stream, "content length");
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

                ObjectMetadata metadata = await client.Object.GetMetadataAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertEqual(expected.Length, (int)metadata.Size, "metadata size matches stream length");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingGetStreamReadOnlyAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                S3ObjectStream stream = await client.Object.GetStreamAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);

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
                AssertThrows<ObjectDisposedException>(() => ReadInto(stream, buffer, 0, buffer.Length));
                await AssertThrowsAsync<ObjectDisposedException>(() => stream.ReadAsync(buffer, 0, buffer.Length, ct)).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingGetStreamMissingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetStreamAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchKey.ToString(), SyntheticMissingObjectKey)).ConfigureAwait(false);

                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetStreamAsync(SyntheticMissingBucketName, SyntheticHelloKey, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchBucket.ToString())).ConfigureAwait(false);

                // Error responses release their connections: subsequent requests still succeed.
                using (S3ObjectStream stream = await client.Object.GetStreamAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false))
                using (StreamReader reader = new StreamReader(stream))
                {
                    AssertEqual(SyntheticHelloContent, await reader.ReadToEndAsync().ConfigureAwait(false), "content after errors");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingGetStreamRangeAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                NameValueCollection headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
                headers.Add("Range", "bytes=6-9");

                using (S3ObjectStream stream = await client.Object.GetStreamAsync(SyntheticBucketName, SyntheticHelloKey, headers: headers, token: ct).ConfigureAwait(false))
                using (StreamReader reader = new StreamReader(stream))
                {
                    AssertContentLength(server, 4L, stream, "partial content length");
                    AssertEqual("from", await reader.ReadToEndAsync().ConfigureAwait(false), "partial content");
                }

                AssertEqual("bytes=6-9", server.LastRequestHeaders?["Range"], "Range header received");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingGetStreamInvalidRangeAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                NameValueCollection headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
                headers.Add("Range", "bytes=5000-6000");

                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetStreamAsync(SyntheticBucketName, SyntheticHelloKey, headers: headers, token: ct),
                    exception => AssertWebException(exception, 416, ErrorCode.InvalidRange.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingGetStreamVersionIdAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                using (S3ObjectStream stream = await client.Object.GetStreamAsync(SyntheticBucketName, SyntheticHelloKey, "version-42", token: ct).ConfigureAwait(false))
                {
                    AssertEqual("/" + SyntheticBucketName + "/" + SyntheticHelloKey + "?versionId=version-42", server.LastRawPathAndQuery, "request path and query");
                }

                using (S3LiteHashingWriteStream destination = new S3LiteHashingWriteStream())
                {
                    await client.Object.GetToStreamAsync(SyntheticBucketName, SyntheticHelloKey, destination, "version-43", token: ct).ConfigureAwait(false);
                    AssertEqual("/" + SyntheticBucketName + "/" + SyntheticHelloKey + "?versionId=version-43", server.LastRawPathAndQuery, "GetToStreamAsync path and query");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingGetStreamSmallReadsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(SyntheticBucketName, SyntheticSmallGeneratedKey, SmallGeneratedLength);
                byte[] expected = S3LitePatternStream.ToArray((int)SmallGeneratedLength);
                byte[] actual = new byte[expected.Length];
                int[] chunkSizes = new int[] { 1, 7, 4096, 13, 65537, 3 };
                int offset = 0;
                int chunk = 0;

                using (S3ObjectStream stream = await client.Object.GetStreamAsync(SyntheticBucketName, SyntheticSmallGeneratedKey, token: ct).ConfigureAwait(false))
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

        internal static async Task TestStreamingGetStreamEarlyDisposeAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(SyntheticBucketName, SyntheticGeneratedKey, LargeStreamLength);

                for (int i = 0; i < 3; i++)
                {
                    using (S3ObjectStream stream = await client.Object.GetStreamAsync(SyntheticBucketName, SyntheticGeneratedKey, token: ct).ConfigureAwait(false))
                    {
                        byte[] buffer = new byte[1024];
                        int read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false);
                        AssertTrue(read > 0, "Some data should be read before disposing.");
                        AssertEqual((int)S3LitePatternStream.ByteAt(0), (int)buffer[0], "first byte");
                    }
                }

                byte[] hello = await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertEqual(SyntheticHelloContent, Encoding.UTF8.GetString(hello), "content after early disposal");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingGetToStreamRoundTripAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                byte[] prefix = GetBytes("prefix:");
                byte[] body = GetBytes(SyntheticHelloContent);

                using (MemoryStream destination = new MemoryStream())
                {
                    destination.Write(prefix, 0, prefix.Length);

                    long written = await client.Object.GetToStreamAsync(SyntheticBucketName, SyntheticHelloKey, destination, token: ct).ConfigureAwait(false);

                    AssertEqual((long)body.Length, written, "bytes written");
                    AssertTrue(destination.CanWrite, "The destination stream must not be disposed.");

                    byte[] expected = prefix.Concat(body).ToArray();
                    AssertByteArraysEqual(expected, destination.ToArray(), "destination content");
                }

                server.SeedGeneratedObject(SyntheticBucketName, SyntheticSmallGeneratedKey, SmallGeneratedLength);

                using (MemoryStream destination = new MemoryStream())
                {
                    long written = await client.Object.GetToStreamAsync(SyntheticBucketName, SyntheticSmallGeneratedKey, destination, token: ct).ConfigureAwait(false);
                    AssertEqual(SmallGeneratedLength, written, "generated bytes written");
                    AssertByteArraysEqual(S3LitePatternStream.ToArray((int)SmallGeneratedLength), destination.ToArray(), "generated content");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingGetToStreamMissingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                using (MemoryStream destination = new MemoryStream())
                {
                    await AssertThrowsAsync<WebException>(
                        () => client.Object.GetToStreamAsync(SyntheticBucketName, SyntheticMissingObjectKey, destination, token: ct),
                        exception => AssertWebException(exception, 404, ErrorCode.NoSuchKey.ToString())).ConfigureAwait(false);

                    AssertEqual(0L, destination.Length, "destination length after a failed download");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingGetToStreamRangeAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(SyntheticBucketName, SyntheticSmallGeneratedKey, SmallGeneratedLength);

                NameValueCollection headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
                headers.Add("Range", "bytes=100000-");

                using (MemoryStream destination = new MemoryStream())
                {
                    long written = await client.Object.GetToStreamAsync(SyntheticBucketName, SyntheticSmallGeneratedKey, destination, headers: headers, token: ct).ConfigureAwait(false);
                    AssertEqual(SmallGeneratedLength - 100000, written, "ranged bytes written");

                    byte[] expected = new byte[(int)(SmallGeneratedLength - 100000)];
                    S3LitePatternStream.Fill(expected, 0, expected.Length, 100000);
                    AssertByteArraysEqual(expected, destination.ToArray(), "ranged content");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingGetToStreamDestinationFailureAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteFailingWriteStream destination = new S3LiteFailingWriteStream())
                {
                    await AssertThrowsAsync<IOException>(
                        () => client.Object.GetToStreamAsync(SyntheticBucketName, SyntheticHelloKey, destination, token: ct)).ConfigureAwait(false);
                }

                byte[] hello = await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertEqual(SyntheticHelloContent, Encoding.UTF8.GetString(hello), "content after a destination failure");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingLargeGetStreamAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(SyntheticBucketName, SyntheticGeneratedKey, LargeStreamLength);
                string expectedHash = PatternSha256(LargeStreamLength);
                byte[] buffer = new byte[81920];

                await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);

                long before = GC.GetTotalAllocatedBytes(true);
                long total = 0;
                string actualHash;

                using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
                using (S3ObjectStream stream = await client.Object.GetStreamAsync(SyntheticBucketName, SyntheticGeneratedKey, token: ct).ConfigureAwait(false))
                {
                    AssertContentLength(server, LargeStreamLength, stream, "content length");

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

                AssertEqual(LargeStreamLength, total, "bytes read");
                AssertEqual(expectedHash, actualHash, "SHA-256 of the bytes read");
                AssertAllocatedLessThanQuarter(allocated, LargeStreamLength, "GetStreamAsync download");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestStreamingLargeGetToStreamAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(SyntheticBucketName, SyntheticGeneratedKey, LargeStreamLength);
                string expectedHash = PatternSha256(LargeStreamLength);

                await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);

                using (S3LiteHashingWriteStream destination = new S3LiteHashingWriteStream())
                {
                    long before = GC.GetTotalAllocatedBytes(true);
                    long written = await client.Object.GetToStreamAsync(SyntheticBucketName, SyntheticGeneratedKey, destination, token: ct).ConfigureAwait(false);
                    long allocated = GC.GetTotalAllocatedBytes(true) - before;

                    AssertEqual(LargeStreamLength, written, "bytes written");
                    AssertEqual(LargeStreamLength, destination.Written, "bytes received by the destination");
                    AssertEqual(expectedHash, destination.Sha256, "SHA-256 of the bytes written");
                    AssertAllocatedLessThanQuarter(allocated, LargeStreamLength, "GetToStreamAsync download");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        private static void AssertContentLength(S3LiteSyntheticServer server, long expected, S3ObjectStream stream, string label)
        {
            if (server.ChunkedResponses)
            {
                // A chunked response carries no Content-Length, so the length is unknown: ContentLength is null and
                // Length throws, as documented on S3ObjectStream.
                AssertNull(stream.ContentLength, label + " (chunked response)");
                AssertThrows<NotSupportedException>(() => { long length = stream.Length; });
                return;
            }

            AssertEqual(expected, stream.ContentLength ?? -1, label);
            AssertEqual(expected, stream.Length, "stream length");
        }
    }
}
