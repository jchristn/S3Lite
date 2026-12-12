namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// ObjectLifecycle suite: live object write, read, list, and delete.
    /// </summary>
    internal static class S3LiteObjectLifecycleTests
    {
        internal static TestSuiteDescriptor BuildObjectLifecycleSuite(S3LiteTestSettings settings)
        {
            string suiteId = "ObjectLifecycle";
            S3LiteTestContext context = new S3LiteTestContext(settings);
            string bucketRequiredReason = "Set S3LITE_TEST_BUCKET or pass --bucket to run write and cleanup tests.";
            string writeTestsSkippedReason = "Write tests were disabled through configuration.";
            string cleanupSkippedReason = "Cleanup was disabled through configuration.";

            return new TestSuiteDescriptor(
                suiteId,
                "Object write, read, overwrite, and cleanup operations",
                new List<TestCaseDescriptor>
                {
                    CreateWriteCaseOrSkip(settings, suiteId, "WriteSmallObject", "Object.WriteAsync writes a text object", bucketRequiredReason, writeTestsSkippedReason, ct => TestWriteSmallObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "SmallObjectExists", "Object.ExistsAsync confirms the new text object", bucketRequiredReason, writeTestsSkippedReason, ct => TestSmallObjectExistsAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "SmallObjectMetadata", "Object.GetMetadataAsync returns metadata for the text object", bucketRequiredReason, writeTestsSkippedReason, ct => TestSmallObjectMetadataAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "ReadSmallObject", "Object.GetAsync reads the text object", bucketRequiredReason, writeTestsSkippedReason, ct => TestReadSmallObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "OverwriteSmallObject", "Object.WriteAsync overwrites an existing object", bucketRequiredReason, writeTestsSkippedReason, ct => TestOverwriteSmallObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "ReadOverwrittenObject", "Object.GetAsync reads overwritten content", bucketRequiredReason, writeTestsSkippedReason, ct => TestReadOverwrittenObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "WriteLargeObject", "Object.WriteAsync writes a 1 MB payload", bucketRequiredReason, writeTestsSkippedReason, ct => TestWriteLargeObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "ReadLargeObject", "Object.GetAsync reads the 1 MB payload", bucketRequiredReason, writeTestsSkippedReason, ct => TestReadLargeObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "WriteEmptyObject", "Object.WriteAsync writes an empty object", bucketRequiredReason, writeTestsSkippedReason, ct => TestWriteEmptyObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "ReadEmptyObject", "Object.GetAsync reads an empty object", bucketRequiredReason, writeTestsSkippedReason, ct => TestReadEmptyObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "WriteSpecialCharacterObject", "Object.WriteAsync stores keys with spaces", bucketRequiredReason, writeTestsSkippedReason, ct => TestWriteSpecialCharacterObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "ReadSpecialCharacterObject", "Object.GetAsync reads keys with spaces", bucketRequiredReason, writeTestsSkippedReason, ct => TestReadSpecialCharacterObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "ListByPrefix", "Bucket.ListAsync filters by the suite prefix", bucketRequiredReason, writeTestsSkippedReason, ct => TestListByPrefixAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "ListByDelimiter", "Bucket.ListAsync returns multiple common prefixes", bucketRequiredReason, writeTestsSkippedReason, ct => TestListByDelimiterAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "WriteStreamObject", "Object.WriteAsync(Stream) uploads a seekable 1 MB stream", bucketRequiredReason, writeTestsSkippedReason, ct => TestWriteStreamObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "ReadStreamObject", "Object.GetStreamAsync reads the streamed 1 MB object", bucketRequiredReason, writeTestsSkippedReason, ct => TestReadStreamObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "WriteNonSeekableStreamObject", "Object.WriteAsync(Stream) uploads a non-seekable stream of just over 5 MB", bucketRequiredReason, writeTestsSkippedReason, ct => TestWriteNonSeekableStreamObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "ReadNonSeekableStreamObjectToStream", "Object.GetToStreamAsync downloads the non-seekable upload intact", bucketRequiredReason, writeTestsSkippedReason, ct => TestReadPatternObjectToStreamAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "ReadStreamRange", "Object.GetStreamAsync honors a Range header", bucketRequiredReason, writeTestsSkippedReason, ct => TestReadStreamRangeAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "WriteEmptyStreamObject", "Object.WriteAsync(Stream) with contentLength 0 writes an empty object", bucketRequiredReason, writeTestsSkippedReason, ct => TestWriteEmptyStreamObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "GetStreamMissingObject", "Object.GetStreamAsync reports 404 for a missing key", bucketRequiredReason, writeTestsSkippedReason, ct => TestGetStreamMissingObjectAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "WriteBatchObjects", "Object.WriteAsync stores the batch-delete fixtures", bucketRequiredReason, writeTestsSkippedReason, ct => TestWriteBatchObjectsAsync(context, ct)),
                    CreateWriteCaseOrSkip(settings, suiteId, "DeleteMultipleObjects", "Object.DeleteMultipleAsync removes several objects in one request", bucketRequiredReason, writeTestsSkippedReason, ct => TestDeleteMultipleObjectsAsync(context, ct)),
                    settings.HasBucket && !settings.SkipWriteTests && !settings.SkipCleanup
                        ? new TestCaseDescriptor(
                            suiteId,
                            "CleanupObjects",
                            "Object.DeleteAsync removes all suite artifacts",
                            ct => TestCleanupObjectsAsync(context, ct))
                        : CreateSkipCase(
                            suiteId,
                            "CleanupObjects",
                            "Object.DeleteAsync removes all suite artifacts",
                            !settings.HasBucket ? bucketRequiredReason : (settings.SkipWriteTests ? writeTestsSkippedReason : cleanupSkippedReason))
                });
        }

        internal static async Task TestMissingObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            bool exists = await client.Object.ExistsAsync(context.BucketName, context.MissingObjectKey, token: cancellationToken).ConfigureAwait(false);
            Require(!exists, "Missing object '" + context.MissingObjectKey + "' unexpectedly exists.");
        }

        internal static async Task TestWriteSmallObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            byte[] data = context.GetUtf8Bytes(context.SmallContent);

            await client.Object.WriteAsync(
                context.BucketName,
                context.SmallObjectKey,
                data,
                "text/plain",
                token: cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSmallObjectExistsAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            bool exists = await client.Object.ExistsAsync(context.BucketName, context.SmallObjectKey, token: cancellationToken).ConfigureAwait(false);
            Require(exists, "Small test object '" + context.SmallObjectKey + "' does not exist after write.");
        }

        internal static async Task TestSmallObjectMetadataAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            ObjectMetadata metadata = await client.Object.GetMetadataAsync(context.BucketName, context.SmallObjectKey, token: cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("GetMetadataAsync returned null for '" + context.SmallObjectKey + "'.");

            Require(String.Equals(metadata.Key, context.SmallObjectKey, StringComparison.Ordinal), "Metadata returned key '" + metadata.Key + "' instead of '" + context.SmallObjectKey + "'.");
            Require(metadata.Size == context.GetUtf8Bytes(context.SmallContent).Length, "Metadata reported size " + metadata.Size.ToString() + " instead of the expected " + context.GetUtf8Bytes(context.SmallContent).Length.ToString() + ".");
        }

        internal static async Task TestReadSmallObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            byte[] data = await client.Object.GetAsync(context.BucketName, context.SmallObjectKey, token: cancellationToken).ConfigureAwait(false);
            string content = Encoding.UTF8.GetString(data);

            Require(String.Equals(content, context.SmallContent, StringComparison.Ordinal), "Small object content did not match the original payload.");
        }

        internal static async Task TestOverwriteSmallObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            byte[] data = context.GetUtf8Bytes(context.OverwriteContent);

            await client.Object.WriteAsync(
                context.BucketName,
                context.SmallObjectKey,
                data,
                "text/plain",
                token: cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestReadOverwrittenObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            byte[] data = await client.Object.GetAsync(context.BucketName, context.SmallObjectKey, token: cancellationToken).ConfigureAwait(false);
            string content = Encoding.UTF8.GetString(data);

            Require(String.Equals(content, context.OverwriteContent, StringComparison.Ordinal), "Overwritten object content did not match the expected payload.");
        }

        internal static async Task TestWriteLargeObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();

            await client.Object.WriteAsync(
                context.BucketName,
                context.LargeObjectKey,
                context.LargeContent,
                "application/octet-stream",
                token: cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestReadLargeObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            byte[] data = await client.Object.GetAsync(context.BucketName, context.LargeObjectKey, token: cancellationToken).ConfigureAwait(false);

            Require(data.Length == context.LargeContent.Length, "Large object length " + data.Length.ToString() + " did not match the expected " + context.LargeContent.Length.ToString() + " bytes.");
            Require(data.SequenceEqual(context.LargeContent), "Large object bytes did not match the original payload.");
        }

        internal static async Task TestWriteEmptyObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();

            await client.Object.WriteAsync(
                context.BucketName,
                context.EmptyObjectKey,
                Array.Empty<byte>(),
                "text/plain",
                token: cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestReadEmptyObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            byte[] data = await client.Object.GetAsync(context.BucketName, context.EmptyObjectKey, token: cancellationToken).ConfigureAwait(false);

            Require(data.Length == 0, "Expected an empty object but received " + data.Length.ToString() + " bytes.");
        }

        internal static async Task TestWriteSpecialCharacterObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            byte[] data = context.GetUtf8Bytes(context.SpecialContent);

            await client.Object.WriteAsync(
                context.BucketName,
                context.SpecialObjectKey,
                data,
                "text/plain",
                token: cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestReadSpecialCharacterObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            byte[] data = await client.Object.GetAsync(context.BucketName, context.SpecialObjectKey, token: cancellationToken).ConfigureAwait(false);
            string content = Encoding.UTF8.GetString(data);

            Require(String.Equals(content, context.SpecialContent, StringComparison.Ordinal), "Special-character key content did not match the expected payload.");
        }

        internal static async Task TestListByPrefixAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();
            ListBucketResult result = await client.Bucket.ListAsync(context.BucketName, prefix: context.ObjectPrefix, token: cancellationToken).ConfigureAwait(false);
            List<ObjectMetadata> contents = result.Contents ?? throw new InvalidOperationException("Bucket.ListAsync returned a null contents collection for prefix '" + context.ObjectPrefix + "'.");

            Require(result != null, "Bucket.ListAsync returned null when filtering by prefix.");
            List<string?> keys = contents.Select(metadata => metadata.Key).ToList();

            Require(keys.Contains(context.SmallObjectKey), "Prefix listing did not include '" + context.SmallObjectKey + "'.");
            Require(keys.Contains(context.LargeObjectKey), "Prefix listing did not include '" + context.LargeObjectKey + "'.");
            Require(keys.Contains(context.EmptyObjectKey), "Prefix listing did not include '" + context.EmptyObjectKey + "'.");
            Require(keys.Contains(context.SpecialObjectKey), "Prefix listing did not include '" + context.SpecialObjectKey + "'.");
        }

        internal static async Task TestListByDelimiterAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();
            string prefix = context.ObjectPrefix + "delimiter-test/";
            string firstPrefix = prefix + "first/";
            string secondPrefix = prefix + "second/";
            string directKey = prefix + "direct.txt";
            byte[] data = context.GetUtf8Bytes("delimiter test");

            await client.Object.WriteAsync(context.BucketName, directKey, data, token: cancellationToken).ConfigureAwait(false);
            await client.Object.WriteAsync(context.BucketName, firstPrefix + "item.txt", data, token: cancellationToken).ConfigureAwait(false);
            await client.Object.WriteAsync(context.BucketName, secondPrefix + "item.txt", data, token: cancellationToken).ConfigureAwait(false);

            ListBucketResult result = await client.Bucket.ListAsync(
                context.BucketName, prefix: prefix, delimiter: "/", token: cancellationToken).ConfigureAwait(false);

            Require(!result.IsTruncated, "Delimiter listing unexpectedly returned a truncated page.");
            Require(result.CommonPrefixes.Prefixes.Count == 2, "Delimiter listing did not return exactly two common prefixes.");
            Require(result.CommonPrefixes.Prefixes.Contains(firstPrefix), "Delimiter listing did not include '" + firstPrefix + "'.");
            Require(result.CommonPrefixes.Prefixes.Contains(secondPrefix), "Delimiter listing did not include '" + secondPrefix + "'.");
            Require(result.Contents.Count == 1 && result.Contents[0].Key == directKey,
                "Delimiter listing should return only the direct child object.");
        }

        internal static async Task TestWriteBatchObjectsAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();

            await client.Object.WriteAsync(
                context.BucketName,
                context.BatchObjectKeyOne,
                context.GetUtf8Bytes("batch one"),
                "text/plain",
                token: cancellationToken).ConfigureAwait(false);

            await client.Object.WriteAsync(
                context.BucketName,
                context.BatchObjectKeyTwo,
                context.GetUtf8Bytes("batch two"),
                "text/plain",
                token: cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestDeleteMultipleObjectsAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            S3Client client = context.CreateClient();

            DeleteResult result = await client.Object.DeleteMultipleAsync(
                context.BucketName,
                new List<string> { context.BatchObjectKeyOne, context.BatchObjectKeyTwo },
                token: cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("DeleteMultipleAsync returned null.");

            Require(result.Errors.Count == 0, "DeleteMultipleAsync reported " + result.Errors.Count.ToString() + " unexpected per-object error(s).");
            Require(result.Deleted.Count == 2, "DeleteMultipleAsync reported " + result.Deleted.Count.ToString() + " deleted object(s) instead of the expected 2.");

            List<string?> deletedKeys = result.Deleted.Select(deleted => deleted.Key).ToList();
            Require(deletedKeys.Contains(context.BatchObjectKeyOne), "DeleteMultipleAsync result did not include '" + context.BatchObjectKeyOne + "'.");
            Require(deletedKeys.Contains(context.BatchObjectKeyTwo), "DeleteMultipleAsync result did not include '" + context.BatchObjectKeyTwo + "'.");

            bool firstExists = await client.Object.ExistsAsync(context.BucketName, context.BatchObjectKeyOne, token: cancellationToken).ConfigureAwait(false);
            bool secondExists = await client.Object.ExistsAsync(context.BucketName, context.BatchObjectKeyTwo, token: cancellationToken).ConfigureAwait(false);

            Require(!firstExists, "Batch delete did not remove '" + context.BatchObjectKeyOne + "'.");
            Require(!secondExists, "Batch delete did not remove '" + context.BatchObjectKeyTwo + "'.");
        }

        internal static async Task TestCleanupObjectsAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await context.CleanupObjectsAsync(cancellationToken).ConfigureAwait(false);

            S3Client client = context.CreateClient();

            foreach (string key in context.CleanupKeys)
            {
                cancellationToken.ThrowIfCancellationRequested();

                bool exists = await client.Object.ExistsAsync(context.BucketName, key, token: cancellationToken).ConfigureAwait(false);
                Require(!exists, "Cleanup did not remove object '" + key + "'.");
            }
        }

        internal static async Task TestWriteStreamObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();

            using (MemoryStream source = new MemoryStream(context.LargeContent))
            {
                await client.Object.WriteAsync(context.BucketName, context.StreamObjectKey, source, source.Length, "application/octet-stream", token: cancellationToken).ConfigureAwait(false);
                Require(source.CanRead, "WriteAsync(Stream) must not dispose the caller's stream.");
            }

            ObjectMetadata metadata = await client.Object.GetMetadataAsync(context.BucketName, context.StreamObjectKey, token: cancellationToken).ConfigureAwait(false);
            Require(metadata.Size == context.LargeContent.Length, "Streamed object size " + metadata.Size.ToString() + " did not match " + context.LargeContent.Length.ToString() + ".");
        }

        internal static async Task TestReadStreamObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();

            using (S3ObjectStream stream = await client.Object.GetStreamAsync(context.BucketName, context.StreamObjectKey, token: cancellationToken).ConfigureAwait(false))
            using (MemoryStream copy = new MemoryStream())
            {
                Require(stream.ContentLength == context.LargeContent.Length, "GetStreamAsync reported content length " + stream.ContentLength + ".");
                await stream.CopyToAsync(copy, 65536, cancellationToken).ConfigureAwait(false);
                Require(copy.ToArray().SequenceEqual(context.LargeContent), "Streamed object bytes did not match the original payload.");
                Require(stream.BytesRead == context.LargeContent.Length, "BytesRead was " + stream.BytesRead.ToString() + ".");
            }
        }

        internal static async Task TestWriteNonSeekableStreamObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();

            using (S3LitePatternStream source = new S3LitePatternStream(context.PatternObjectLength))
            {
                await client.Object.WriteAsync(context.BucketName, context.PatternObjectKey, source, context.PatternObjectLength, token: cancellationToken).ConfigureAwait(false);
            }
        }

        internal static async Task TestReadPatternObjectToStreamAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();

            using (S3LiteHashingWriteStream destination = new S3LiteHashingWriteStream())
            {
                long written = await client.Object.GetToStreamAsync(context.BucketName, context.PatternObjectKey, destination, token: cancellationToken).ConfigureAwait(false);
                Require(written == context.PatternObjectLength, "GetToStreamAsync wrote " + written.ToString() + " bytes instead of " + context.PatternObjectLength.ToString() + ".");
                Require(destination.Sha256 == PatternSha256(context.PatternObjectLength), "Downloaded pattern object hash did not match the uploaded content.");
            }
        }

        internal static async Task TestReadStreamRangeAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();
            NameValueCollection headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
            headers.Add("Range", "bytes=1048576-1048675");

            using (S3ObjectStream stream = await client.Object.GetStreamAsync(context.BucketName, context.PatternObjectKey, headers: headers, token: cancellationToken).ConfigureAwait(false))
            using (MemoryStream copy = new MemoryStream())
            {
                await stream.CopyToAsync(copy, 4096, cancellationToken).ConfigureAwait(false);

                byte[] expected = new byte[100];
                S3LitePatternStream.Fill(expected, 0, expected.Length, 1048576);
                Require(copy.ToArray().SequenceEqual(expected), "Ranged bytes did not match the expected slice (received " + copy.Length.ToString() + " bytes).");
            }
        }

        internal static async Task TestWriteEmptyStreamObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();

            using (MemoryStream source = new MemoryStream())
            {
                await client.Object.WriteAsync(context.BucketName, context.EmptyStreamObjectKey, source, 0, token: cancellationToken).ConfigureAwait(false);
            }

            byte[] data = await client.Object.GetAsync(context.BucketName, context.EmptyStreamObjectKey, token: cancellationToken).ConfigureAwait(false);
            Require(data.Length == 0, "Expected an empty object but received " + data.Length.ToString() + " bytes.");
        }

        internal static async Task TestGetStreamMissingObjectAsync(S3LiteTestContext context, CancellationToken cancellationToken)
        {
            S3Client client = context.CreateClient();

            try
            {
                using (S3ObjectStream stream = await client.Object.GetStreamAsync(context.BucketName, context.MissingObjectKey, token: cancellationToken).ConfigureAwait(false))
                {
                }
            }
            catch (WebException exception)
            {
                object? statusCode = exception.Data["StatusCode"];
                Require(statusCode is int code && code == 404, "Expected a 404 for a missing key but found " + statusCode + ".");
                return;
            }

            throw new InvalidOperationException("GetStreamAsync did not throw for a missing key.");
        }
    }
}
