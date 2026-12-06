namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteMultipartTestHelpers;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Live multipart tests against a real S3 or S3-compatible endpoint.  Parts use the S3 minimum of 5 MiB.
    /// </summary>
    internal static class S3LiteMultipartLiveTests
    {
        private const long _FiveMiB = 5L * 1024 * 1024;
        private const string _ContentType = "application/x-s3lite-multipart";

        internal static TestSuiteDescriptor BuildMultipartLifecycleSuite(S3LiteTestSettings settings)
        {
            string suiteId = "MultipartLifecycle";
            S3LiteTestContext context = new S3LiteTestContext(settings);
            string bucketRequired = "Set S3LITE_TEST_BUCKET or pass --bucket to run multipart tests.";
            string writesSkipped = "Write tests were disabled through configuration.";

            return new TestSuiteDescriptor(
                suiteId,
                "Multipart uploads against the configured endpoint",
                new List<TestCaseDescriptor>
                {
                    CreateWriteCaseOrSkip(settings, suiteId, "UploadNonSeekable", "Multipart.UploadAsync uploads 5 MiB + 5 MiB + 12,345 bytes from a non-seekable stream", bucketRequired, writesSkipped, ct => TestUploadNonSeekableAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "LowLevelExplicitParts", "Create, two explicit parts, ListParts, and Complete produce the expected object", bucketRequired, writesSkipped, ct => TestLowLevelExplicitPartsAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "AbortRemovesUpload", "AbortMultipartUploadAsync removes the upload from ListMultipartUploadsAsync", bucketRequired, writesSkipped, ct => TestAbortRemovesUploadAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "UploadFileConcurrent", "Multipart.UploadFileAsync uploads a file with three concurrent parts", bucketRequired, writesSkipped, ct => TestUploadFileConcurrentAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "CleanupMultipart", "Multipart objects and any stray uploads under the run prefix are removed", bucketRequired, writesSkipped, ct => TestCleanupAsync(context, ct))
                });
        }

        internal static async Task TestUploadNonSeekableAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();
            long length = 2 * _FiveMiB + 12345;
            string key = Key(context, "non-seekable.bin");
            MultipartUploadOptions options = new MultipartUploadOptions();
            options.MultipartThreshold = 0;
            options.PartSize = _FiveMiB;

            UploadResult result;
            using (S3LitePatternStream source = new S3LitePatternStream(length))
            {
                Require(!source.CanSeek, "The pattern stream should not be seekable.");
                result = await client.Multipart.UploadAsync(context.BucketName, key, source, length, _ContentType, options, token: cancellationToken).ConfigureAwait(false);
            }

            Require(result.IsMultipart && result.PartCount == 3, "Expected a 3-part multipart upload but got " + result.PartCount + " part(s), multipart " + result.IsMultipart + ".");
            await VerifyPatternObjectAsync(client, context.BucketName, key, length, cancellationToken).ConfigureAwait(false);

            ObjectMetadata metadata = await client.Object.GetMetadataAsync(context.BucketName, key, token: cancellationToken).ConfigureAwait(false);
            Require(metadata.ContentType == _ContentType, "Expected content type " + _ContentType + " but found " + metadata.ContentType + ".");
        }

        internal static async Task TestLowLevelExplicitPartsAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();
            long length = _FiveMiB + 1000;
            string key = Key(context, "low-level.bin");

            string uploadId = await client.Multipart.CreateMultipartUploadAsync(context.BucketName, key, token: cancellationToken).ConfigureAwait(false);
            List<CompletedPart> parts = new List<CompletedPart>();

            try
            {
                using (S3LitePatternStream source = new S3LitePatternStream(length))
                {
                    parts.Add(await client.Multipart.UploadPartAsync(context.BucketName, key, uploadId, 1, source, _FiveMiB, token: cancellationToken).ConfigureAwait(false));
                    parts.Add(await client.Multipart.UploadPartAsync(context.BucketName, key, uploadId, 2, source, 1000, token: cancellationToken).ConfigureAwait(false));
                }

                ListPartsResult listed = await client.Multipart.ListPartsAsync(context.BucketName, key, uploadId, token: cancellationToken).ConfigureAwait(false);
                Require(listed.Parts.Count == 2, "ListParts returned " + listed.Parts.Count + " parts instead of 2.");
                Require(listed.Parts[0].Size == _FiveMiB && listed.Parts[1].Size == 1000, "ListParts reported sizes " + listed.Parts[0].Size + " and " + listed.Parts[1].Size + ".");

                CompleteMultipartUploadResult complete = await client.Multipart.CompleteMultipartUploadAsync(context.BucketName, key, uploadId, parts, token: cancellationToken).ConfigureAwait(false);
                Require(!String.IsNullOrEmpty(complete.ETag), "Complete did not return an ETag.");
            }
            catch (Exception)
            {
                await TryAbortAsync(client, context.BucketName, key, uploadId).ConfigureAwait(false);
                throw;
            }

            await VerifyPatternObjectAsync(client, context.BucketName, key, length, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestAbortRemovesUploadAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();
            string key = Key(context, "aborted.bin");
            string uploadId = await client.Multipart.CreateMultipartUploadAsync(context.BucketName, key, token: cancellationToken).ConfigureAwait(false);

            using (MemoryStream part = new MemoryStream(S3LitePatternStream.ToArray(1024)))
            {
                await client.Multipart.UploadPartAsync(context.BucketName, key, uploadId, 1, part, 1024, token: cancellationToken).ConfigureAwait(false);
            }

            // List by the exact key: MinIO only matches uploads whose key equals the prefix, while AWS and Less3 also
            // match shorter prefixes.  The exact key works everywhere.
            ListMultipartUploadsResult before = await client.Multipart.ListMultipartUploadsAsync(context.BucketName, key, token: cancellationToken).ConfigureAwait(false);
            Require(before.Uploads.Any(u => u.UploadId == uploadId), "ListMultipartUploads did not include the new upload.");

            await client.Multipart.AbortMultipartUploadAsync(context.BucketName, key, uploadId, token: cancellationToken).ConfigureAwait(false);

            ListMultipartUploadsResult after = await client.Multipart.ListMultipartUploadsAsync(context.BucketName, key, token: cancellationToken).ConfigureAwait(false);
            Require(!after.Uploads.Any(u => u.UploadId == uploadId), "ListMultipartUploads still lists the aborted upload.");

            bool exists = await client.Object.ExistsAsync(context.BucketName, key, token: cancellationToken).ConfigureAwait(false);
            Require(!exists, "An aborted upload must not create an object.");
        }

        internal static async Task TestUploadFileConcurrentAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();
            long length = 3 * _FiveMiB + 777;
            string key = Key(context, "file-concurrent.bin");
            string path = WritePatternFile(length);

            try
            {
                MultipartUploadOptions options = new MultipartUploadOptions();
                options.MultipartThreshold = 0;
                options.PartSize = _FiveMiB;
                options.MaxConcurrentParts = 3;

                UploadResult result = await client.Multipart.UploadFileAsync(context.BucketName, key, path, options: options, token: cancellationToken).ConfigureAwait(false);
                Require(result.PartCount == 4, "Expected 4 parts but got " + result.PartCount + ".");
            }
            finally
            {
                TryDelete(path);
            }

            await VerifyPatternObjectAsync(client, context.BucketName, key, length, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestCleanupAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();
            List<string> failures = new List<string>();

            foreach (string name in new[] { "non-seekable.bin", "low-level.bin", "aborted.bin", "file-concurrent.bin" })
            {
                string key = Key(context, name);

                // Abort any upload a failed case left behind (listed by exact key; see TestAbortRemovesUploadAsync).
                ListMultipartUploadsResult stray = await client.Multipart.ListMultipartUploadsAsync(context.BucketName, key, token: cancellationToken).ConfigureAwait(false);
                foreach (MultipartUpload upload in stray.Uploads)
                {
                    if (upload.Key == key && upload.UploadId != null) await TryAbortAsync(client, context.BucketName, key, upload.UploadId).ConfigureAwait(false);
                }

                try
                {
                    await client.Object.DeleteAsync(context.BucketName, key, token: cancellationToken).ConfigureAwait(false);
                }
                catch (WebException e) when (e.Data["StatusCode"] is int code && code == 404)
                {
                }
                catch (Exception e)
                {
                    failures.Add(name + ": " + e.Message);
                }
            }

            Require(failures.Count == 0, "Cleanup failed: " + String.Join("; ", failures));
        }

        private static string Key(S3LiteTestContext context, string name)
        {
            return context.ObjectPrefix + "multipart/" + name;
        }

        private static async Task VerifyPatternObjectAsync(S3Client client, string bucket, string key, long length, CancellationToken token)
        {
            using (S3LiteHashingWriteStream destination = new S3LiteHashingWriteStream())
            {
                long written = await client.Object.GetToStreamAsync(bucket, key, destination, token: token).ConfigureAwait(false);
                Require(written == length, "Downloaded " + written + " bytes instead of " + length + ".");
                Require(destination.Sha256 == PatternSha256(length), "Downloaded content hash did not match the uploaded content.");
            }
        }

        private static async Task TryAbortAsync(S3Client client, string bucket, string key, string uploadId)
        {
            try
            {
                await client.Multipart.AbortMultipartUploadAsync(bucket, key, uploadId).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Best effort during cleanup.
            }
        }
    }
}
