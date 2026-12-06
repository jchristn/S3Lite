namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using AWSSignatureGenerator;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteSyntheticConstants;
    using static Test.Shared.S3LiteSyntheticHarness;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Synthetic object API tests.
    /// </summary>
    internal static class S3LiteSyntheticObjectTests
    {
        internal static async Task TestSyntheticObjectDeleteDeniedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.DeleteAsync(SyntheticBucketName, SyntheticHelloKey, token: ct),
                    exception => AssertWebException(exception, 403, ErrorCode.AccessDenied.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectDeleteMissingAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                await client.Object.DeleteAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct).ConfigureAwait(false);
                AssertFalse(server.ObjectExists(SyntheticBucketName, SyntheticMissingObjectKey), "Missing object should still be absent after delete.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectDeleteMultipleDeniedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.DeleteMultipleAsync(SyntheticBucketName, new[] { SyntheticHelloKey }, token: ct),
                    exception => AssertWebException(exception, 403, ErrorCode.AccessDenied.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectDeleteMultipleRemovesObjectsAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string keyA = GenerateObjectKey();
                string keyB = GenerateObjectKey();
                string keyC = GenerateObjectKey();

                await client.Object.WriteAsync(SyntheticBucketName, keyA, GetBytes("a"), "text/plain", token: ct).ConfigureAwait(false);
                await client.Object.WriteAsync(SyntheticBucketName, keyB, GetBytes("b"), "text/plain", token: ct).ConfigureAwait(false);
                await client.Object.WriteAsync(SyntheticBucketName, keyC, GetBytes("c"), "text/plain", token: ct).ConfigureAwait(false);

                DeleteResult result = await client.Object.DeleteMultipleAsync(
                    SyntheticBucketName,
                    new List<ObjectIdentifier>
                    {
                        new ObjectIdentifier(keyA),
                        new ObjectIdentifier(keyB),
                        new ObjectIdentifier(keyC)
                    },
                    token: ct).ConfigureAwait(false);

                AssertEqual(3, result.Deleted.Count, "deleted object count");
                AssertEqual(0, result.Errors.Count, "delete error count");
                AssertTrue(result.Deleted.Any(deleted => String.Equals(deleted.Key, keyA, StringComparison.Ordinal)), "Deleted list should contain keyA.");
                AssertTrue(result.Deleted.Any(deleted => String.Equals(deleted.Key, keyB, StringComparison.Ordinal)), "Deleted list should contain keyB.");
                AssertTrue(result.Deleted.Any(deleted => String.Equals(deleted.Key, keyC, StringComparison.Ordinal)), "Deleted list should contain keyC.");
                AssertFalse(server.ObjectExists(SyntheticBucketName, keyA), "keyA should be removed from the synthetic server.");
                AssertFalse(server.ObjectExists(SyntheticBucketName, keyB), "keyB should be removed from the synthetic server.");
                AssertFalse(server.ObjectExists(SyntheticBucketName, keyC), "keyC should be removed from the synthetic server.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectDeleteMultipleByKeysAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string keyA = GenerateObjectKey();
                string keyB = GenerateObjectKey();

                await client.Object.WriteAsync(SyntheticBucketName, keyA, GetBytes("a"), "text/plain", token: ct).ConfigureAwait(false);
                await client.Object.WriteAsync(SyntheticBucketName, keyB, GetBytes("b"), "text/plain", token: ct).ConfigureAwait(false);

                DeleteResult result = await client.Object.DeleteMultipleAsync(
                    SyntheticBucketName,
                    new[] { keyA, keyB },
                    token: ct).ConfigureAwait(false);

                AssertEqual(2, result.Deleted.Count, "deleted object count (keys overload)");
                AssertEqual(0, result.Errors.Count, "delete error count (keys overload)");
                AssertFalse(server.ObjectExists(SyntheticBucketName, keyA), "keyA should be removed via the keys overload.");
                AssertFalse(server.ObjectExists(SyntheticBucketName, keyB), "keyB should be removed via the keys overload.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectDeleteMultiplePartialFailureAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string existingKey = GenerateObjectKey();
                string missingKey = GenerateObjectKey();

                await client.Object.WriteAsync(SyntheticBucketName, existingKey, GetBytes("x"), "text/plain", token: ct).ConfigureAwait(false);

                DeleteResult result = await client.Object.DeleteMultipleAsync(
                    SyntheticBucketName,
                    new[] { existingKey, missingKey },
                    token: ct).ConfigureAwait(false);

                AssertEqual(1, result.Deleted.Count, "partial-failure deleted count");
                AssertEqual(1, result.Errors.Count, "partial-failure error count");
                AssertEqual(existingKey, result.Deleted[0].Key, "partial-failure deleted key");
                AssertEqual(missingKey, result.Errors[0].Key, "partial-failure errored key");
                AssertEqual(ErrorCode.NoSuchKey.ToString(), result.Errors[0].Code, "partial-failure error code");
                AssertFalse(server.ObjectExists(SyntheticBucketName, existingKey), "The existing key should be removed even when another key fails.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectDeleteMultipleQuietAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string keyA = GenerateObjectKey();
                string keyB = GenerateObjectKey();

                await client.Object.WriteAsync(SyntheticBucketName, keyA, GetBytes("a"), "text/plain", token: ct).ConfigureAwait(false);
                await client.Object.WriteAsync(SyntheticBucketName, keyB, GetBytes("b"), "text/plain", token: ct).ConfigureAwait(false);

                DeleteResult result = await client.Object.DeleteMultipleAsync(
                    SyntheticBucketName,
                    new[] { keyA, keyB },
                    quiet: true,
                    token: ct).ConfigureAwait(false);

                AssertEqual(0, result.Deleted.Count, "quiet-mode deleted count");
                AssertEqual(0, result.Errors.Count, "quiet-mode error count");
                AssertFalse(server.ObjectExists(SyntheticBucketName, keyA), "keyA should be removed in quiet mode.");
                AssertFalse(server.ObjectExists(SyntheticBucketName, keyB), "keyB should be removed in quiet mode.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectDeleteMultipleMissingBucketAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.DeleteMultipleAsync(SyntheticMissingBucketName, new[] { "one.txt", "two.txt" }, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchBucket.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectExistsFalseAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                bool exists = await client.Object.ExistsAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct).ConfigureAwait(false);
                AssertFalse(exists, "Missing object should not exist.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectExistsTrueAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                bool exists = await client.Object.ExistsAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertTrue(exists, "Seeded object should exist.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectGetBytesAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                byte[] data = await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);

                AssertByteArraysEqual(GetBytes(SyntheticHelloContent), data, "synthetic object bytes");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectGetMetadataAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                ObjectMetadata metadata = await client.Object.GetMetadataAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);

                AssertEqual(SyntheticHelloKey, metadata.Key, "metadata key");
                AssertEqual(GetBytes(SyntheticHelloContent).LongLength, metadata.Size, "metadata size");
                AssertEqual("text/plain", metadata.ContentType, "metadata content type");
                AssertTrue(!String.IsNullOrWhiteSpace(metadata.ETag), "Metadata ETag should not be empty.");
                AssertTrue((metadata.ETag ?? "").StartsWith("\"", StringComparison.Ordinal), "Metadata ETag should be quoted.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectGetMetadataRepeatedHeadersAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                server.AddRepeatedObjectResponseHeader("Set-Cookie", "first=1; Path=/");
                server.AddRepeatedObjectResponseHeader("Set-Cookie", "second=2; Path=/");
                server.AddRepeatedObjectResponseHeader("x-amz-meta-tag", "one");
                server.AddRepeatedObjectResponseHeader("x-amz-meta-tag", "two");

                DateTime beforeRequestUtc = DateTime.UtcNow;
                ObjectMetadata metadata = await client.Object.GetMetadataAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);

                AssertEqual(SyntheticHelloKey, metadata.Key, "metadata key");
                AssertEqual(GetBytes(SyntheticHelloContent).LongLength, metadata.Size, "metadata size");
                AssertEqual("text/plain", metadata.ContentType, "metadata content type");
                AssertTrue(!String.IsNullOrWhiteSpace(metadata.ETag), "Metadata ETag should not be empty.");
                AssertTrue((metadata.ETag ?? "").StartsWith("\"", StringComparison.Ordinal), "Metadata ETag should be quoted.");
                AssertFalse((metadata.ETag ?? "").Contains(","), "Metadata ETag should not absorb repeated header values.");
                AssertTrue(metadata.LastModified.ToUniversalTime() <= beforeRequestUtc, "Metadata LastModified should be parsed from the seeded object.");

                byte[] data = await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                AssertByteArraysEqual(GetBytes(SyntheticHelloContent), data, "synthetic object bytes with repeated headers");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectGetMetadataMissingObjectAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetMetadataAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct),
                    exception => AssertWebException(exception, 404, String.Empty)).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectGetMissingBucketAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetAsync(SyntheticMissingBucketName, SyntheticHelloKey, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchBucket.ToString(), SyntheticHelloKey)).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectGetMissingObjectAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.GetAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchKey.ToString(), SyntheticMissingObjectKey)).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectOverwriteAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] originalData = GetBytes("original");
                byte[] updatedData = GetBytes("updated");

                await client.Object.WriteAsync(SyntheticBucketName, key, originalData, "text/plain", token: ct).ConfigureAwait(false);
                await client.Object.WriteAsync(SyntheticBucketName, key, updatedData, "application/json", token: ct).ConfigureAwait(false);

                byte[] downloaded = await client.Object.GetAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);
                ObjectMetadata metadata = await client.Object.GetMetadataAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);

                AssertByteArraysEqual(updatedData, downloaded, "overwritten object data");
                AssertEqual("application/json", metadata.ContentType, "overwritten content type");
                AssertEqual(updatedData.LongLength, metadata.Size, "overwritten object size");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectSpecialCharacterKeyAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = "folder/file with spaces.txt";
                byte[] payload = GetBytes("special payload");

                await client.Object.WriteAsync(SyntheticBucketName, key, payload, "text/plain", token: ct).ConfigureAwait(false);
                byte[] downloaded = await client.Object.GetAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);

                AssertByteArraysEqual(payload, downloaded, "special-character key payload");
                AssertTrue(server.ObjectExists(SyntheticBucketName, key), "Synthetic server should store keys with spaces.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectVersionIdParameterAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = GetBytes("versioned payload");

                await client.Object.WriteAsync(SyntheticBucketName, key, payload, "text/plain", token: ct).ConfigureAwait(false);

                bool exists = await client.Object.ExistsAsync(SyntheticBucketName, key, versionId: "version-1", token: ct).ConfigureAwait(false);
                ObjectMetadata metadata = await client.Object.GetMetadataAsync(SyntheticBucketName, key, versionId: "version-1", token: ct).ConfigureAwait(false);
                byte[] downloaded = await client.Object.GetAsync(SyntheticBucketName, key, versionId: "version-1", token: ct).ConfigureAwait(false);

                await client.Object.DeleteAsync(SyntheticBucketName, key, versionId: "version-1", token: ct).ConfigureAwait(false);

                AssertTrue(exists, "ExistsAsync should succeed when a versionId is supplied.");
                AssertEqual(key, metadata.Key, "versioned metadata key");
                AssertByteArraysEqual(payload, downloaded, "versioned download payload");
                AssertFalse(server.ObjectExists(SyntheticBucketName, key), "Versioned delete should remove the object.");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectWriteDeniedAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, false, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.WriteAsync(SyntheticBucketName, GenerateObjectKey(), GetBytes("denied"), "text/plain", token: ct),
                    exception => AssertWebException(exception, 403, ErrorCode.AccessDenied.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectWriteMissingBucketAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                await AssertThrowsAsync<WebException>(
                    () => client.Object.WriteAsync(SyntheticMissingBucketName, GenerateObjectKey(), GetBytes("payload"), "text/plain", token: ct),
                    exception => AssertWebException(exception, 404, ErrorCode.NoSuchBucket.ToString())).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectWriteNullDataAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();

                await client.Object.WriteAsync(SyntheticBucketName, key, null!, "application/octet-stream", token: ct).ConfigureAwait(false);
                byte[] downloaded = await client.Object.GetAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);

                AssertEqual(0, downloaded.Length, "null-data object length");
                AssertEqual(0, server.GetObjectData(SyntheticBucketName, key).Length, "stored null-data object length");
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestSyntheticObjectWriteReadDeleteRoundTripAsync(RequestTransportMode mode, CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(mode, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                byte[] payload = GetBytes("{\"hello\":\"world\"}");

                await client.Object.WriteAsync(SyntheticBucketName, key, payload, "application/json", token: ct).ConfigureAwait(false);
                AssertEqual("application/json", server.GetObjectContentType(SyntheticBucketName, key), "stored content type");

                bool exists = await client.Object.ExistsAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);
                byte[] downloaded = await client.Object.GetAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);

                await client.Object.DeleteAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);

                AssertTrue(exists, "Written object should exist.");
                AssertByteArraysEqual(payload, downloaded, "round-trip payload");
                AssertFalse(server.ObjectExists(SyntheticBucketName, key), "Deleted object should be removed from the synthetic server.");
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
