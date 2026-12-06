namespace Test.Shared
{
    using System;
    using System.IO;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteMultipartTestHelpers;
    using static Test.Shared.S3LiteSyntheticConstants;
    using static Test.Shared.S3LiteSyntheticHarness;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Synthetic tests for multipart failure handling: abort on failure, abort failures, and cancellation.
    /// </summary>
    internal static class S3LiteMultipartFailureTests
    {
        internal static async Task TestPartFailureAbortsAsync(RequestTransportMode mode, int concurrency, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                byte[] payload = S3LitePatternStream.ToArray(6 * SmallPartSize);
                string key = GenerateObjectKey();
                server.Multipart.FailPartNumber = 3;
                server.Multipart.PartDelay = TimeSpan.FromMilliseconds(20);

                await AssertThrowsAsync<WebException>(
                    () => client.Multipart.UploadFromFactoryAsync(SyntheticBucketName, key, () => new MemoryStream(payload, false), payload.Length, options: SmallOptions(concurrency), token: ct),
                    exception =>
                    {
                        AssertWebException(exception, 500, ErrorCode.InternalError.ToString());
                        AssertTrue(exception.Data["UploadId"] is string, "The exception should carry the upload ID.");
                        AssertNull(exception.Data["AbortException"], "abort exception");
                    }).ConfigureAwait(false);

                AssertEqual(1, server.Multipart.AbortCalls, "abort calls");
                AssertEqual(0, server.Multipart.UploadCount, "uploads remaining");
                AssertFalse(server.ObjectExists(SyntheticBucketName, key), "A failed upload must not create an object.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestAbortFailureRecordedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                long length = 2L * SmallPartSize;
                server.Multipart.FailPartNumber = 1;
                server.Multipart.FailAbort = true;

                using (S3LitePatternStream source = new S3LitePatternStream(length))
                {
                    await AssertThrowsAsync<WebException>(
                        () => client.Multipart.UploadAsync(SyntheticBucketName, GenerateObjectKey(), source, length, options: SmallOptions(), token: ct),
                        exception =>
                        {
                            AssertWebException(exception, 500, ErrorCode.InternalError.ToString());
                            AssertTrue(exception.Data["AbortException"] is WebException, "The abort failure should be attached to the original exception.");
                            AssertTrue(exception.Data["UploadId"] is string, "The exception should carry the upload ID.");
                        }).ConfigureAwait(false);
                }

                AssertEqual(1, server.Multipart.AbortCalls, "abort calls");
                AssertEqual(1, server.Multipart.UploadCount, "uploads remaining after a failed abort");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestAbortOnFailureDisabledAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                long length = 2L * SmallPartSize;
                server.Multipart.FailPartNumber = 2;
                MultipartUploadOptions options = SmallOptions();
                options.AbortOnFailure = false;
                string? uploadId = null;

                using (S3LitePatternStream source = new S3LitePatternStream(length))
                {
                    await AssertThrowsAsync<WebException>(
                        () => client.Multipart.UploadAsync(SyntheticBucketName, GenerateObjectKey(), source, length, options: options, token: ct),
                        exception => uploadId = exception.Data["UploadId"] as string).ConfigureAwait(false);
                }

                AssertEqual(0, server.Multipart.AbortCalls, "abort calls");
                AssertEqual(1, server.Multipart.UploadCount, "uploads remaining");
                AssertNotNull(uploadId, "upload ID in exception data");

                ListMultipartUploadsResult listed = await client.Multipart.ListMultipartUploadsAsync(SyntheticBucketName, token: ct).ConfigureAwait(false);
                AssertEqual(uploadId, listed.Uploads[0].UploadId, "listed upload ID");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestCancellationAbortsAsync(RequestTransportMode mode, int concurrency, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                byte[] payload = S3LitePatternStream.ToArray(8 * SmallPartSize);
                server.Multipart.PartDelay = TimeSpan.FromMilliseconds(50);

                using (CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    MultipartUploadOptions options = SmallOptions(concurrency);
                    options.Progress = new S3LiteProgressRecorder(report => cts.Cancel());

                    await AssertThrowsAsync<OperationCanceledException>(
                        () => client.Multipart.UploadFromFactoryAsync(SyntheticBucketName, GenerateObjectKey(), () => new MemoryStream(payload, false), payload.Length, options: options, token: cts.Token),
                        exception => AssertTrue(exception.Data["UploadId"] is string, "The exception should carry the upload ID.")).ConfigureAwait(false);
                }

                AssertEqual(1, server.Multipart.AbortCalls, "abort calls");

                // A part already in flight when the abort is processed can be rejected with NoSuchUpload; either way
                // the upload must be gone once the server has finished the in-flight requests.
                for (int i = 0; i < 50 && server.Multipart.UploadCount > 0; i++) await Task.Delay(20, ct).ConfigureAwait(false);
                AssertEqual(0, server.Multipart.UploadCount, "uploads remaining");
                AssertTrue(server.Multipart.PartsReceived < 8, "Cancellation should stop the remaining parts.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestCompleteErrorAbortsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                long length = 2L * SmallPartSize;
                server.Multipart.CompleteReturnsError = true;

                using (S3LitePatternStream source = new S3LitePatternStream(length))
                {
                    await AssertThrowsAsync<WebException>(
                        () => client.Multipart.UploadAsync(SyntheticBucketName, GenerateObjectKey(), source, length, options: SmallOptions(), token: ct),
                        exception => AssertWebException(exception, 200, ErrorCode.InternalError.ToString())).ConfigureAwait(false);
                }

                AssertEqual(1, server.Multipart.AbortCalls, "abort calls");
                AssertEqual(0, server.Multipart.UploadCount, "uploads remaining");
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
