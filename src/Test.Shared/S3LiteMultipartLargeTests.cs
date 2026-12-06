namespace Test.Shared
{
    using System;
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
    /// 64 MiB multipart uploads into the synthetic sink bucket: content hash and bounded allocation.
    /// </summary>
    internal static class S3LiteMultipartLargeTests
    {
        internal static async Task TestLargeSequentialUploadAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedSinkBucket(SyntheticSinkBucketName);
                MultipartUploadOptions options = new MultipartUploadOptions();
                options.MultipartThreshold = 0;

                await WarmUpAsync(client, options, ct).ConfigureAwait(false);

                long before = GC.GetTotalAllocatedBytes(true);
                UploadResult result;

                using (S3LitePatternStream source = new S3LitePatternStream(LargeStreamLength))
                {
                    result = await client.Multipart.UploadAsync(SyntheticSinkBucketName, "large-mpu.bin", source, LargeStreamLength, options: options, token: ct).ConfigureAwait(false);
                }

                long allocated = GC.GetTotalAllocatedBytes(true) - before;

                AssertEqual(8, result.PartCount, "part count (8 MiB parts)");
                AssertEqual(LargeStreamLength, server.LastSinkLength, "sink length");
                AssertEqual(PatternSha256(LargeStreamLength), server.LastSinkSha256, "sink SHA-256");
                AssertAllocatedLessThanQuarter(allocated, LargeStreamLength, "sequential multipart upload");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestLargeConcurrentFileUploadAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                server.SeedSinkBucket(SyntheticSinkBucketName);
                string path = WritePatternFile(LargeStreamLength);

                try
                {
                    MultipartUploadOptions options = new MultipartUploadOptions();
                    options.MultipartThreshold = 0;
                    options.MaxConcurrentParts = 4;

                    await WarmUpAsync(client, options, ct).ConfigureAwait(false);

                    long before = GC.GetTotalAllocatedBytes(true);
                    UploadResult result = await client.Multipart.UploadFileAsync(SyntheticSinkBucketName, "large-file-mpu.bin", path, options: options, token: ct).ConfigureAwait(false);
                    long allocated = GC.GetTotalAllocatedBytes(true) - before;

                    AssertEqual(8, result.PartCount, "part count (8 MiB parts)");
                    AssertTrue(server.Multipart.PeakInFlightParts <= 4, "Peak concurrency exceeded the limit.");
                    AssertEqual(LargeStreamLength, server.LastSinkLength, "sink length");
                    AssertEqual(PatternSha256(LargeStreamLength), server.LastSinkSha256, "sink SHA-256");
                    AssertAllocatedLessThanQuarter(allocated, LargeStreamLength, "concurrent multipart file upload");
                }
                finally
                {
                    TryDelete(path);
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        private static async Task WarmUpAsync(S3Client client, MultipartUploadOptions options, CancellationToken ct)
        {
            // JIT, connection setup, and first-use allocations are excluded from the measurement.
            MultipartUploadOptions warm = SmallOptions(options.MaxConcurrentParts);
            byte[] payload = S3LitePatternStream.ToArray(2 * SmallPartSize);
            await client.Multipart.UploadFromFactoryAsync(SyntheticSinkBucketName, "warmup.bin", () => new System.IO.MemoryStream(payload, false), payload.Length, options: warm, token: ct).ConfigureAwait(false);
        }
    }
}
