namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using Touchstone.Core;
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteMultipartTestHelpers;
    using static Test.Shared.S3LiteSyntheticConstants;
    using static Test.Shared.S3LiteSyntheticHarness;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Synthetic tests for UploadAsync, UploadFileAsync, and UploadFromFactoryAsync.
    /// </summary>
    internal static class S3LiteMultipartHighLevelTests
    {
        internal static async Task TestUploadBelowThresholdAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = S3LitePatternStream.ToArray(1000);

                using (MemoryStream source = new MemoryStream(payload))
                {
                    UploadResult result = await client.Multipart.UploadAsync(SyntheticBucketName, key, source, source.Length, "text/x-small", token: ct).ConfigureAwait(false);
                    AssertFalse(result.IsMultipart, "A small object should use a single PUT.");
                    AssertNull(result.UploadId, "single PUT upload ID");
                    AssertEqual(1, result.PartCount, "single PUT part count");
                    AssertEqual(1000L, result.Size, "result size");
                    AssertTrue(!String.IsNullOrEmpty(result.ETag), "Single PUT should return an ETag.");
                }

                AssertByteArraysEqual(payload, server.GetObjectData(SyntheticBucketName, key), "stored object");
                AssertEqual("text/x-small", server.GetObjectContentType(SyntheticBucketName, key), "stored content type");
                AssertEqual(0, server.Multipart.PartsReceived, "parts received");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestUploadEmptyAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();

                using (MemoryStream source = new MemoryStream())
                {
                    UploadResult result = await client.Multipart.UploadAsync(SyntheticBucketName, key, source, 0, options: SmallOptions(), token: ct).ConfigureAwait(false);
                    AssertFalse(result.IsMultipart, "An empty object should use a single PUT even with a zero threshold.");
                }

                AssertEqual(0, server.GetObjectData(SyntheticBucketName, key).Length, "stored object length");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestUploadNonSeekableMultipartAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = S3LitePatternStream.ToArray(3 * SmallPartSize + 123);

                using (S3LiteNonSeekableStream source = new S3LiteNonSeekableStream(new MemoryStream(payload)))
                {
                    UploadResult result = await client.Multipart.UploadAsync(SyntheticBucketName, key, source, payload.Length, "application/x-mpu", SmallOptions(), token: ct).ConfigureAwait(false);
                    AssertTrue(result.IsMultipart, "The upload should use multipart.");
                    AssertEqual(4, result.PartCount, "part count");
                    AssertEqual((long)SmallPartSize, result.PartSize, "part size");
                    AssertTrue(!String.IsNullOrEmpty(result.UploadId), "Multipart result should carry the upload ID.");
                    AssertTrue(result.ETag != null && result.ETag.EndsWith("-4\"", StringComparison.Ordinal), "Multipart ETag: " + result.ETag);
                }

                AssertByteArraysEqual(payload, server.GetObjectData(SyntheticBucketName, key), "stored object");
                AssertEqual("application/x-mpu", server.GetObjectContentType(SyntheticBucketName, key), "stored content type");
                AssertEqual(1, server.Multipart.PeakInFlightParts, "peak concurrent parts");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestUploadPositionedStreamAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] all = S3LitePatternStream.ToArray(100 + 2 * SmallPartSize);
                byte[] expected = all.Skip(100).ToArray();

                using (MemoryStream source = new MemoryStream(all))
                {
                    source.Position = 100;
                    UploadResult result = await client.Multipart.UploadAsync(SyntheticBucketName, key, source, expected.Length, options: SmallOptions(), token: ct).ConfigureAwait(false);
                    AssertEqual(2, result.PartCount, "exact multiple part count");
                    AssertEqual((long)all.Length, source.Position, "source position after upload");
                }

                AssertByteArraysEqual(expected, server.GetObjectData(SyntheticBucketName, key), "stored object");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestUploadProgressAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                long length = 5L * SmallPartSize + 7;
                S3LiteProgressRecorder recorder = new S3LiteProgressRecorder();
                MultipartUploadOptions options = SmallOptions();
                options.Progress = recorder;

                using (S3LitePatternStream source = new S3LitePatternStream(length))
                {
                    await client.Multipart.UploadAsync(SyntheticBucketName, GenerateObjectKey(), source, length, options: options, token: ct).ConfigureAwait(false);
                }

                List<MultipartUploadProgress> reports = recorder.Reports;
                AssertEqual(6, reports.Count, "progress report count");
                for (int i = 0; i < reports.Count; i++)
                {
                    AssertEqual(i + 1, reports[i].PartsCompleted, "parts completed in report " + i);
                    AssertEqual(i + 1, reports[i].PartNumber, "part number in report " + i);
                    AssertEqual(6, reports[i].TotalParts, "total parts");
                    AssertEqual(length, reports[i].TotalBytes, "total bytes");
                    if (i > 0) AssertTrue(reports[i].BytesUploaded > reports[i - 1].BytesUploaded, "Bytes uploaded must increase.");
                }

                AssertEqual(length, reports[reports.Count - 1].BytesUploaded, "final bytes uploaded");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestUploadFileAsync(RequestTransportMode mode, int concurrency, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                long length = 10L * SmallPartSize + 5;
                string path = WritePatternFile(length);

                try
                {
                    string key = GenerateObjectKey();
                    server.Multipart.PartDelay = TimeSpan.FromMilliseconds(40);
                    S3LiteProgressRecorder recorder = new S3LiteProgressRecorder();
                    MultipartUploadOptions options = SmallOptions(concurrency);
                    options.Progress = recorder;

                    UploadResult result = await client.Multipart.UploadFileAsync(SyntheticBucketName, key, path, options: options, token: ct).ConfigureAwait(false);

                    AssertEqual(11, result.PartCount, "part count");
                    AssertEqual(length, result.Size, "result size");
                    AssertByteArraysEqual(File.ReadAllBytes(path), server.GetObjectData(SyntheticBucketName, key), "stored object");
                    AssertTrue(server.Multipart.PeakInFlightParts <= concurrency, "Peak concurrency " + server.Multipart.PeakInFlightParts + " exceeded the limit " + concurrency + ".");
                    if (concurrency > 1) AssertTrue(server.Multipart.PeakInFlightParts > 1, "Parts should have been uploaded concurrently.");
                    else AssertEqual(1, server.Multipart.PeakInFlightParts, "peak concurrent parts");
                    AssertEqual(length, recorder.Reports.Max(r => r.BytesUploaded), "final bytes uploaded");
                    AssertEqual(11, recorder.Reports.Count, "progress report count");
                }
                finally
                {
                    TryDelete(path);
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestUploadFromFactoryAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                byte[] payload = S3LitePatternStream.ToArray(6 * SmallPartSize);
                string key = GenerateObjectKey();
                int calls = 0;
                server.Multipart.PartDelay = TimeSpan.FromMilliseconds(20);

                UploadResult result = await client.Multipart.UploadFromFactoryAsync(
                    SyntheticBucketName,
                    key,
                    () =>
                    {
                        Interlocked.Increment(ref calls);
                        return new MemoryStream(payload, false);
                    },
                    payload.Length,
                    options: SmallOptions(3),
                    token: ct).ConfigureAwait(false);

                AssertEqual(6, result.PartCount, "part count");
                AssertEqual(6, calls, "factory calls (one per part)");
                AssertTrue(server.Multipart.PeakInFlightParts <= 3, "Peak concurrency exceeded the limit.");
                AssertByteArraysEqual(payload, server.GetObjectData(SyntheticBucketName, key), "stored object");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestFactoryNonSeekableRejectedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                byte[] payload = S3LitePatternStream.ToArray(2 * SmallPartSize);

                await AssertThrowsAsync<ArgumentException>(
                    () => client.Multipart.UploadFromFactoryAsync(
                        SyntheticBucketName,
                        GenerateObjectKey(),
                        () => new S3LiteNonSeekableStream(new MemoryStream(payload)),
                        payload.Length,
                        options: SmallOptions(),
                        token: ct)).ConfigureAwait(false);

                AssertEqual(1, server.Multipart.AbortCalls, "abort calls");
                AssertEqual(0, server.Multipart.UploadCount, "uploads remaining");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestPartSizeGrowsToFitPartCountAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                long length = 3L * 1024 * 1024 + 1;
                MultipartUploadOptions options = SmallOptions();
                options.MaximumPartCount = 2;

                using (S3LitePatternStream source = new S3LitePatternStream(length))
                {
                    UploadResult result = await client.Multipart.UploadAsync(SyntheticBucketName, GenerateObjectKey(), source, length, options: options, token: ct).ConfigureAwait(false);
                    AssertEqual(2L * 1024 * 1024, result.PartSize, "grown part size (rounded up to a whole MiB)");
                    AssertEqual(2, result.PartCount, "part count");
                }
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
