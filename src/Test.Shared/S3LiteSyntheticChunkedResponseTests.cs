namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteSyntheticConstants;
    using static Test.Shared.S3LiteSyntheticHarness;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Tests for S3 responses sent with HTTP 'Transfer-Encoding: chunked', as returned by many S3-compatible gateways
    /// and reverse proxies (RestWrapper issue #15).  Each test runs inside a chunked-response scope and confirms that the
    /// synthetic server really sent chunked responses, so a pass cannot come from Content-Length framing.
    /// </summary>
    internal static class S3LiteSyntheticChunkedResponseTests
    {
        private const string ChunkedGeneratedKey = "generated/chunked.bin";
        private const long ChunkedGeneratedLength = 3L * 1024 * 1024 + 17;

        internal static async Task TestChunkedServerSendsChunkedEncodingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                AssertTrue(server.ChunkedResponses, "The synthetic server should be in chunked-response mode.");

                using HttpClient probe = server.CreateHttpClient();

                // Read headers before the body is buffered: HttpClient computes Content-Length for a buffered body.
                using (HttpResponseMessage get = await probe.GetAsync(server.BaseUrl + "/" + SyntheticBucketName + "/" + SyntheticHelloKey, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    AssertEqual(200, (int)get.StatusCode, "GET status");
                    AssertTrue(get.Headers.TransferEncodingChunked == true, "GET should use Transfer-Encoding: chunked.");
                    AssertNull(get.Content.Headers.ContentLength, "GET Content-Length");
                    AssertByteArraysEqual(GetBytes(SyntheticHelloContent), await get.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false), "GET body");
                }

                using (HttpRequestMessage headRequest = new HttpRequestMessage(HttpMethod.Head, server.BaseUrl + "/" + SyntheticBucketName + "/" + SyntheticHelloKey))
                using (HttpResponseMessage head = await probe.SendAsync(headRequest, ct).ConfigureAwait(false))
                {
                    AssertEqual(200, (int)head.StatusCode, "HEAD status");
                    AssertFalse(head.Headers.TransferEncodingChunked == true, "HEAD should not use Transfer-Encoding: chunked.");
                    AssertEqual(GetBytes(SyntheticHelloContent).LongLength, head.Content.Headers.ContentLength ?? -1, "HEAD Content-Length");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestChunkedListBucketsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                ListAllMyBucketsResult result = await client.Service.ListBucketsAsync(token: ct).ConfigureAwait(false);

                AssertTrue(result.Buckets.BucketList.Any(bucket => String.Equals(bucket.Name, SyntheticBucketName, StringComparison.Ordinal)), "Synthetic bucket should appear in the bucket list.");
                AssertChunkedResponsesSent(server, 1);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestChunkedListObjectsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                ListBucketResult all = await client.Bucket.ListAsync(SyntheticBucketName, token: ct).ConfigureAwait(false);
                AssertEqual(4, all.Contents.Count, "object count");
                AssertTrue(all.Contents.Any(o => String.Equals(o.Key, SyntheticHelloKey, StringComparison.Ordinal)), "Listing should contain the hello object.");

                ListBucketResult page = await client.Bucket.ListAsync(SyntheticBucketName, maxKeys: 2, token: ct).ConfigureAwait(false);
                AssertEqual(2, page.Contents.Count, "first page count");
                AssertTrue(page.IsTruncated, "First page should be truncated.");

                ListBucketResult prefixed = await client.Bucket.ListAsync(SyntheticBucketName, prefix: "folder/", token: ct).ConfigureAwait(false);
                AssertEqual(2, prefixed.Contents.Count, "prefix count");

                AssertChunkedResponsesSent(server, 3);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestChunkedGetBytesAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                byte[] data = await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);

                AssertByteArraysEqual(GetBytes(SyntheticHelloContent), data, "object bytes");
                AssertChunkedResponsesSent(server, 1);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestChunkedGetStreamGeneratedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(SyntheticBucketName, ChunkedGeneratedKey, ChunkedGeneratedLength);

                using (S3ObjectStream stream = await client.Object.GetStreamAsync(SyntheticBucketName, ChunkedGeneratedKey, token: ct).ConfigureAwait(false))
                using (S3LiteHashingWriteStream sink = new S3LiteHashingWriteStream())
                {
                    await stream.CopyToAsync(sink, 81920, ct).ConfigureAwait(false);

                    AssertEqual(ChunkedGeneratedLength, stream.BytesRead, "bytes read");
                    AssertEqual(ChunkedGeneratedLength, sink.Written, "bytes written");
                    AssertEqual(PatternSha256(ChunkedGeneratedLength), sink.Sha256, "content hash");
                }

                AssertChunkedResponsesSent(server, 1);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestChunkedGetToStreamGeneratedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                server.SeedGeneratedObject(SyntheticBucketName, ChunkedGeneratedKey, ChunkedGeneratedLength);

                using (S3LiteHashingWriteStream sink = new S3LiteHashingWriteStream())
                {
                    await client.Object.GetToStreamAsync(SyntheticBucketName, ChunkedGeneratedKey, sink, token: ct).ConfigureAwait(false);

                    AssertEqual(ChunkedGeneratedLength, sink.Written, "bytes written");
                    AssertEqual(PatternSha256(ChunkedGeneratedLength), sink.Sha256, "content hash");
                }

                AssertChunkedResponsesSent(server, 1);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestChunkedErrorDocumentAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchKey.ToString(), SyntheticMissingObjectKey)).ConfigureAwait(false);

                await AssertThrowsAsync<WebException>(
                    () => client.Bucket.ListAsync(SyntheticMissingBucketName, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchBucket.ToString())).ConfigureAwait(false);

                AssertChunkedResponsesSent(server, 2);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestChunkedWriteThenReadAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = GetBytes("line one\nline two\r\nline three\n");

                await client.Object.WriteAsync(SyntheticBucketName, key, payload, "text/plain", token: ct).ConfigureAwait(false);
                byte[] downloaded = await client.Object.GetAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);

                AssertByteArraysEqual(payload, downloaded, "downloaded bytes");
                AssertChunkedResponsesSent(server, 1);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestChunkedDeleteMultipleAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string keyA = GenerateObjectKey();
                string keyB = GenerateObjectKey();
                await client.Object.WriteAsync(SyntheticBucketName, keyA, GetBytes("a"), "text/plain", token: ct).ConfigureAwait(false);
                await client.Object.WriteAsync(SyntheticBucketName, keyB, GetBytes("b"), "text/plain", token: ct).ConfigureAwait(false);

                DeleteResult result = await client.Object.DeleteMultipleAsync(
                    SyntheticBucketName,
                    new List<ObjectIdentifier> { new ObjectIdentifier(keyA), new ObjectIdentifier(keyB), new ObjectIdentifier(SyntheticMissingObjectKey) },
                    token: ct).ConfigureAwait(false);

                AssertTrue(result.Deleted.Any(d => String.Equals(d.Key, keyA, StringComparison.Ordinal)), "Deleted list should contain keyA.");
                AssertTrue(result.Deleted.Any(d => String.Equals(d.Key, keyB, StringComparison.Ordinal)), "Deleted list should contain keyB.");
                AssertChunkedResponsesSent(server, 1);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestChunkedMultipartUploadAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] part1 = S3LitePatternStream.ToArray(5 * 1024 * 1024);
                byte[] part2 = GetBytes("tail");

                string uploadId = await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);
                AssertTrue(!String.IsNullOrEmpty(uploadId), "CreateMultipartUploadAsync should return an upload ID.");

                CompletedPart completed1;
                CompletedPart completed2;
                using (MemoryStream ms1 = new MemoryStream(part1))
                    completed1 = await client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, 1, ms1, part1.Length, token: ct).ConfigureAwait(false);
                using (MemoryStream ms2 = new MemoryStream(part2))
                    completed2 = await client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, 2, ms2, part2.Length, token: ct).ConfigureAwait(false);

                ListPartsResult parts = await client.Multipart.ListPartsAsync(SyntheticBucketName, key, uploadId, token: ct).ConfigureAwait(false);
                AssertEqual(2, parts.Parts.Count, "listed part count");

                CompleteMultipartUploadResult completed = await client.Multipart.CompleteMultipartUploadAsync(
                    SyntheticBucketName,
                    key,
                    uploadId,
                    new List<CompletedPart> { completed1, completed2 },
                    token: ct).ConfigureAwait(false);

                AssertTrue(!String.IsNullOrEmpty(completed.ETag), "CompleteMultipartUploadAsync should return an ETag.");
                AssertEqual((long)(part1.Length + part2.Length), (long)server.GetObjectData(SyntheticBucketName, key).Length, "stored object length");
                AssertChunkedResponsesSent(server, 3);
            }, cancellationToken).ConfigureAwait(false);
        }

        private static void AssertChunkedResponsesSent(S3LiteSyntheticServer server, int minimum)
        {
            AssertTrue(
                server.ChunkedResponsesSent >= minimum,
                "Expected at least " + minimum.ToString() + " chunked responses from the synthetic server but saw " + server.ChunkedResponsesSent.ToString() + ".");
        }
    }
}
