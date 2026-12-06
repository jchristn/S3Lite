namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.IO;
    using System.Linq;
    using System.Net;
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
    /// Synthetic tests for the low-level multipart calls.
    /// </summary>
    internal static class S3LiteMultipartLowLevelTests
    {
        internal static async Task TestLowLevelRoundTripAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = S3LitePatternStream.ToArray(2 * 65536 + 1000);
                int validatedBefore = server.SignaturesValidated;

                string uploadId = await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, key, "application/x-mpu", token: ct).ConfigureAwait(false);
                AssertTrue(!String.IsNullOrEmpty(uploadId), "Upload ID should not be empty.");

                List<CompletedPart> parts = new List<CompletedPart>();
                using (MemoryStream source = new MemoryStream(payload))
                {
                    parts.Add(await client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, 1, source, 65536, token: ct).ConfigureAwait(false));
                    parts.Add(await client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, 2, source, 65536, token: ct).ConfigureAwait(false));
                    parts.Add(await client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, 3, source, 1000, token: ct).ConfigureAwait(false));
                    AssertEqual((long)payload.Length, source.Position, "source position after all parts");
                    AssertTrue(source.CanRead, "The caller's stream must not be disposed.");
                }

                // Upload IDs from the synthetic server contain '+', '/', and '='; they must be percent-encoded and signed correctly.
                string? raw = server.LastRawPathAndQuery;
                AssertTrue(raw != null && raw.Contains("%2B") && raw.Contains("%2F") && raw.Contains("%3D"), "The upload ID should be percent-encoded in the query: " + raw);
                AssertEqual("UNSIGNED-PAYLOAD", server.LastRequestHeaders?["x-amz-content-sha256"], "part payload hash header");
                AssertEqual(1000L, server.LastRequestContentLength, "last part Content-Length");
                AssertEqual(1000L, parts[2].Size, "CompletedPart.Size");

                ListPartsResult listed = await client.Multipart.ListPartsAsync(SyntheticBucketName, key, uploadId, token: ct).ConfigureAwait(false);
                AssertEqual(3, listed.Parts.Count, "listed part count");
                AssertEqual(uploadId, listed.UploadId, "listed upload ID");
                AssertEqual(parts[1].ETag, listed.Parts[1].ETag, "listed part ETag");
                AssertEqual(65536L, listed.Parts[0].Size, "listed part size");

                // Supply the parts out of order: the client sorts them.
                List<CompletedPart> shuffled = new List<CompletedPart> { parts[2], parts[0], parts[1] };
                CompleteMultipartUploadResult result = await client.Multipart.CompleteMultipartUploadAsync(SyntheticBucketName, key, uploadId, shuffled, token: ct).ConfigureAwait(false);

                AssertTrue(result.ETag != null && result.ETag.EndsWith("-3\"", StringComparison.Ordinal), "Multipart ETag should end with the part count: " + result.ETag);
                AssertEqual(key, result.Key, "complete result key");
                AssertByteArraysEqual(payload, server.GetObjectData(SyntheticBucketName, key), "stored object");
                AssertEqual("application/x-mpu", server.GetObjectContentType(SyntheticBucketName, key), "stored content type");
                AssertEqual(validatedBefore + 6, server.SignaturesValidated, "validated signature count");
                AssertEqual(0, server.Multipart.UploadCount, "uploads remaining");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestListPartsPagingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                string uploadId = await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);

                for (int i = 1; i <= 5; i++)
                {
                    using (MemoryStream part = new MemoryStream(S3LitePatternStream.ToArray(100)))
                    {
                        await client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, i, part, 100, token: ct).ConfigureAwait(false);
                    }
                }

                List<int> seen = new List<int>();
                int? marker = null;
                int pages = 0;

                while (true)
                {
                    ListPartsResult page = await client.Multipart.ListPartsAsync(SyntheticBucketName, key, uploadId, marker, 2, token: ct).ConfigureAwait(false);
                    pages++;
                    seen.AddRange(page.Parts.Select(p => p.PartNumber));
                    if (!page.IsTruncated) break;
                    marker = page.NextPartNumberMarker;
                    AssertTrue(pages < 10, "Paging did not terminate.");
                }

                AssertEqual(3, pages, "page count");
                AssertEqual("1,2,3,4,5", String.Join(",", seen), "part numbers across pages");

                await client.Multipart.AbortMultipartUploadAsync(SyntheticBucketName, key, uploadId, token: ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestListUploadsPrefixPagingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                List<string> ids = new List<string>();
                ids.Add(await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, "mpu-list/a.bin", token: ct).ConfigureAwait(false));
                ids.Add(await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, "mpu-list/b.bin", token: ct).ConfigureAwait(false));
                ids.Add(await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, "mpu-list/c.bin", token: ct).ConfigureAwait(false));
                string otherId = await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, "other/d.bin", token: ct).ConfigureAwait(false);

                ListMultipartUploadsResult all = await client.Multipart.ListMultipartUploadsAsync(SyntheticBucketName, "mpu-list/", token: ct).ConfigureAwait(false);
                AssertEqual(3, all.Uploads.Count, "uploads under prefix");
                AssertFalse(all.IsTruncated, "single page should not be truncated");
                AssertTrue(all.Uploads.All(u => u.Key != null && u.Key.StartsWith("mpu-list/", StringComparison.Ordinal)), "All uploads should match the prefix.");

                ListMultipartUploadsResult first = await client.Multipart.ListMultipartUploadsAsync(SyntheticBucketName, "mpu-list/", maxUploads: 2, token: ct).ConfigureAwait(false);
                AssertEqual(2, first.Uploads.Count, "first page size");
                AssertTrue(first.IsTruncated, "first page should be truncated");

                ListMultipartUploadsResult second = await client.Multipart.ListMultipartUploadsAsync(
                    SyntheticBucketName, "mpu-list/", first.NextKeyMarker, first.NextUploadIdMarker, 2, token: ct).ConfigureAwait(false);
                AssertEqual(1, second.Uploads.Count, "second page size");
                AssertEqual("mpu-list/c.bin", second.Uploads[0].Key, "second page key");

                await client.Multipart.AbortMultipartUploadAsync(SyntheticBucketName, "mpu-list/a.bin", ids[0], token: ct).ConfigureAwait(false);
                await client.Multipart.AbortMultipartUploadAsync(SyntheticBucketName, "mpu-list/b.bin", ids[1], token: ct).ConfigureAwait(false);
                await client.Multipart.AbortMultipartUploadAsync(SyntheticBucketName, "mpu-list/c.bin", ids[2], token: ct).ConfigureAwait(false);
                await client.Multipart.AbortMultipartUploadAsync(SyntheticBucketName, "other/d.bin", otherId, token: ct).ConfigureAwait(false);

                ListMultipartUploadsResult empty = await client.Multipart.ListMultipartUploadsAsync(SyntheticBucketName, token: ct).ConfigureAwait(false);
                AssertEqual(0, empty.Uploads.Count, "uploads after abort");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestAbortDiscardsUploadAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                string uploadId = await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);

                using (MemoryStream part = new MemoryStream(GetBytes("part")))
                {
                    await client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, 1, part, 4, token: ct).ConfigureAwait(false);
                }

                await client.Multipart.AbortMultipartUploadAsync(SyntheticBucketName, key, uploadId, token: ct).ConfigureAwait(false);
                AssertEqual(0, server.Multipart.UploadCount, "uploads after abort");
                AssertFalse(server.ObjectExists(SyntheticBucketName, key), "An aborted upload must not create an object.");

                using (MemoryStream part = new MemoryStream(GetBytes("late")))
                {
                    await AssertThrowsAsync<WebException>(
                        () => client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, 2, part, 4, token: ct),
                        exception => AssertWebException(exception, 404, ErrorCode.NoSuchUpload.ToString())).ConfigureAwait(false);
                }

                await AssertThrowsAsync<WebException>(
                    () => client.Multipart.AbortMultipartUploadAsync(SyntheticBucketName, key, uploadId, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchUpload.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestCompleteRejectsInvalidPartsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                string uploadId = await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);
                List<CompletedPart> parts = new List<CompletedPart>();

                for (int i = 1; i <= 2; i++)
                {
                    using (MemoryStream part = new MemoryStream(S3LitePatternStream.ToArray(10)))
                    {
                        parts.Add(await client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, i, part, 10, token: ct).ConfigureAwait(false));
                    }
                }

                List<CompletedPart> wrongETag = new List<CompletedPart> { parts[0], new CompletedPart(2, "\"0000\"") };
                await AssertThrowsAsync<WebException>(
                    () => client.Multipart.CompleteMultipartUploadAsync(SyntheticBucketName, key, uploadId, wrongETag, token: ct),
                    exception => AssertWebException(exception, 400, ErrorCode.InvalidPart.ToString())).ConfigureAwait(false);

                List<CompletedPart> unknownPart = new List<CompletedPart> { parts[0], new CompletedPart(7, parts[1].ETag!) };
                await AssertThrowsAsync<WebException>(
                    () => client.Multipart.CompleteMultipartUploadAsync(SyntheticBucketName, key, uploadId, unknownPart, token: ct),
                    exception => AssertWebException(exception, 400, ErrorCode.InvalidPart.ToString())).ConfigureAwait(false);

                server.Multipart.MinimumPartSize = 11;
                await AssertThrowsAsync<WebException>(
                    () => client.Multipart.CompleteMultipartUploadAsync(SyntheticBucketName, key, uploadId, parts, token: ct),
                    exception => AssertWebException(exception, 400, ErrorCode.EntityTooSmall.ToString())).ConfigureAwait(false);
                server.Multipart.MinimumPartSize = 0;

                await AssertThrowsAsync<WebException>(
                    () => client.Multipart.CompleteMultipartUploadAsync(SyntheticBucketName, key, "no-such-upload", parts, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchUpload.ToString())).ConfigureAwait(false);

                // The upload is still usable after the rejected attempts.
                await client.Multipart.CompleteMultipartUploadAsync(SyntheticBucketName, key, uploadId, parts, token: ct).ConfigureAwait(false);
                AssertTrue(server.ObjectExists(SyntheticBucketName, key), "The object should exist after a valid complete.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestCompleteErrorWithOkStatusAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                string uploadId = await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);
                CompletedPart part;

                using (MemoryStream data = new MemoryStream(GetBytes("data")))
                {
                    part = await client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, 1, data, 4, token: ct).ConfigureAwait(false);
                }

                server.Multipart.CompleteReturnsError = true;
                await AssertThrowsAsync<WebException>(
                    () => client.Multipart.CompleteMultipartUploadAsync(SyntheticBucketName, key, uploadId, new[] { part }, token: ct),
                    exception => AssertWebException(exception, 200, ErrorCode.InternalError.ToString())).ConfigureAwait(false);

                AssertFalse(server.ObjectExists(SyntheticBucketName, key), "A failed complete must not create an object.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestHeadersReusedAcrossRequestsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                NameValueCollection headers = new NameValueCollection();
                headers.Add("x-amz-meta-reused", "yes");
                string key = GenerateObjectKey();
                int validatedBefore = server.SignaturesValidated;

                // One collection, many signed requests: each request must get its own date and payload hash.
                string uploadId = await client.Multipart.CreateMultipartUploadAsync(SyntheticBucketName, key, headers: headers, token: ct).ConfigureAwait(false);
                List<CompletedPart> parts = new List<CompletedPart>();
                for (int i = 1; i <= 2; i++)
                {
                    using (MemoryStream data = new MemoryStream(S3LitePatternStream.ToArray(32)))
                    {
                        parts.Add(await client.Multipart.UploadPartAsync(SyntheticBucketName, key, uploadId, i, data, 32, headers, ct).ConfigureAwait(false));
                    }
                }

                await client.Multipart.CompleteMultipartUploadAsync(SyntheticBucketName, key, uploadId, parts, headers, ct).ConfigureAwait(false);
                await client.Object.WriteAsync(SyntheticBucketName, GenerateObjectKey(), GetBytes("one"), headers: headers, token: ct).ConfigureAwait(false);
                await client.Object.WriteAsync(SyntheticBucketName, GenerateObjectKey(), GetBytes("two"), headers: headers, token: ct).ConfigureAwait(false);

                AssertEqual(1, headers.Count, "The caller's header collection must not be modified.");
                AssertEqual("yes", headers["x-amz-meta-reused"], "caller header value");
                AssertEqual(validatedBefore + 6, server.SignaturesValidated, "validated signature count");
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
