namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using static Test.Shared.S3LiteAssert;

    /// <summary>
    /// Argument validation for the multipart APIs and option setters.  No requests are sent: the client points at an
    /// unused port, so a missing guard would surface as a connection failure instead of the expected exception.
    /// </summary>
    internal static class S3LiteMultipartGuardTests
    {
        internal static async Task TestLowLevelGuardsAsync()
        {
            MultipartApis api = CreateClient().Multipart;
            CompletedPart part = new CompletedPart(1, "\"etag\"");

            using (MemoryStream data = new MemoryStream(new byte[4]))
            {
                await AssertThrowsAsync<ArgumentNullException>(() => api.CreateMultipartUploadAsync("", "k")).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => api.CreateMultipartUploadAsync("b", "")).ConfigureAwait(false);

                await AssertThrowsAsync<ArgumentNullException>(() => api.UploadPartAsync("b", "k", "", 1, data, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => api.UploadPartAsync("b", "k", "u", 0, data, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => api.UploadPartAsync("b", "k", "u", 10001, data, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => api.UploadPartAsync("b", "k", "u", 1, null!, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => api.UploadPartAsync("b", "k", "u", 1, data, -1)).ConfigureAwait(false);

                await AssertThrowsAsync<ArgumentNullException>(() => api.CompleteMultipartUploadAsync("b", "k", "u", null!)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentException>(() => api.CompleteMultipartUploadAsync("b", "k", "u", new List<CompletedPart>())).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentException>(() => api.CompleteMultipartUploadAsync("b", "k", "u", new List<CompletedPart> { part, null! })).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentException>(() => api.CompleteMultipartUploadAsync("b", "k", "u", new List<CompletedPart> { part, new CompletedPart(1, "\"other\"") })).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentException>(() => api.CompleteMultipartUploadAsync("b", "k", "u", new List<CompletedPart> { new CompletedPart() })).ConfigureAwait(false);

                await AssertThrowsAsync<ArgumentNullException>(() => api.AbortMultipartUploadAsync("b", "k", "")).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => api.ListPartsAsync("b", "k", "u", -1)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => api.ListPartsAsync("b", "k", "u", null, 0)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => api.ListPartsAsync("b", "k", "u", null, 1001)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => api.ListMultipartUploadsAsync("")).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => api.ListMultipartUploadsAsync("b", maxUploads: 0)).ConfigureAwait(false);
            }

            AssertThrows<ArgumentOutOfRangeException>(() => new CompletedPart(0, "\"e\""));
            AssertThrows<ArgumentNullException>(() => new CompletedPart(1, ""));
        }

        internal static async Task TestHighLevelGuardsAsync()
        {
            MultipartApis api = CreateClient().Multipart;
            MultipartUploadOptions concurrent = new MultipartUploadOptions();
            concurrent.MaxConcurrentParts = 2;

            using (MemoryStream data = new MemoryStream(new byte[4]))
            {
                await AssertThrowsAsync<ArgumentNullException>(() => api.UploadAsync("", "k", data, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => api.UploadAsync("b", "k", null!, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => api.UploadAsync("b", "k", data, -1)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentException>(() => api.UploadAsync("b", "k", data, 4, options: concurrent)).ConfigureAwait(false);

                await AssertThrowsAsync<ArgumentNullException>(() => api.UploadFileAsync("b", "k", "")).ConfigureAwait(false);
                await AssertThrowsAsync<FileNotFoundException>(() => api.UploadFileAsync("b", "k", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")))).ConfigureAwait(false);

                await AssertThrowsAsync<ArgumentNullException>(() => api.UploadFromFactoryAsync("b", "k", null!, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => api.UploadFromFactoryAsync("b", "k", () => new MemoryStream(), -1)).ConfigureAwait(false);
            }
        }

        internal static Task TestOptionGuardsAsync()
        {
            MultipartUploadOptions options = new MultipartUploadOptions();
            AssertEqual(16L * 1024 * 1024, options.MultipartThreshold, "default threshold");
            AssertEqual(8L * 1024 * 1024, options.PartSize, "default part size");
            AssertEqual(5L * 1024 * 1024, options.MinimumPartSize, "default minimum part size");
            AssertEqual(10000, options.MaximumPartCount, "default maximum part count");
            AssertEqual(1, options.MaxConcurrentParts, "default concurrency");
            AssertTrue(options.AbortOnFailure, "AbortOnFailure should default to true.");
            AssertTrue(options.AbortTimeout == TimeSpan.FromSeconds(30), "AbortTimeout should default to 30 seconds.");
            AssertNull(options.Progress, "default progress");

            AssertThrows<ArgumentOutOfRangeException>(() => options.MultipartThreshold = -1);
            AssertThrows<ArgumentOutOfRangeException>(() => options.MultipartThreshold = MultipartUploadOptions.MaximumPartSize + 1);
            AssertThrows<ArgumentOutOfRangeException>(() => options.PartSize = 0);
            AssertThrows<ArgumentOutOfRangeException>(() => options.PartSize = MultipartUploadOptions.MaximumPartSize + 1);
            AssertThrows<ArgumentOutOfRangeException>(() => options.MinimumPartSize = 0);
            AssertThrows<ArgumentOutOfRangeException>(() => options.MaximumPartCount = 0);
            AssertThrows<ArgumentOutOfRangeException>(() => options.MaximumPartCount = 10001);
            AssertThrows<ArgumentOutOfRangeException>(() => options.MaxConcurrentParts = 0);
            AssertThrows<ArgumentOutOfRangeException>(() => options.MaxConcurrentParts = 65);
            AssertThrows<ArgumentOutOfRangeException>(() => options.AbortTimeout = TimeSpan.FromMilliseconds(999));
            AssertThrows<ArgumentOutOfRangeException>(() => options.AbortTimeout = TimeSpan.FromMinutes(11));

            options.MultipartThreshold = 0;
            options.MaxConcurrentParts = 64;
            options.MaximumPartCount = 1;
            options.PartSize = MultipartUploadOptions.MaximumPartSize;
            AssertEqual(64, options.MaxConcurrentParts, "maximum concurrency accepted");
            return Task.CompletedTask;
        }

        private static S3Client CreateClient()
        {
            return new S3Client()
                .WithHostname("127.0.0.1")
                .WithPort(S3LiteTestHelpers.GetUnusedPort())
                .WithProtocol(ProtocolEnum.Http)
                .WithRequestStyle(RequestStyleEnum.PathStyle)
                .WithAccessKey("a")
                .WithSecretKey("s");
        }
    }
}
