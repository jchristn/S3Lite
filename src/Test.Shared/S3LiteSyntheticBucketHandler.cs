namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Handles bucket requests for the synthetic server: HEAD, ListObjectsV2, create, delete, and batch delete.
    /// Thread safe.
    /// </summary>
    internal sealed class S3LiteSyntheticBucketHandler
    {
        private readonly S3LiteSyntheticStore _Store;
        private readonly S3LiteSyntheticResponder _Responder;

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="store">Store.</param>
        /// <param name="responder">Responder.</param>
        internal S3LiteSyntheticBucketHandler(S3LiteSyntheticStore store, S3LiteSyntheticResponder responder)
        {
            _Store = store ?? throw new ArgumentNullException(nameof(store));
            _Responder = responder ?? throw new ArgumentNullException(nameof(responder));
        }

        /// <summary>
        /// Handle a request whose path names a bucket and no key.
        /// </summary>
        /// <param name="request">Request.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True if handled; false if the method and query are not a bucket operation.</returns>
        internal async Task<bool> TryHandleAsync(S3LiteSyntheticRequest request, CancellationToken cancellationToken)
        {
            string bucketName = request.BucketName ?? throw new InvalidOperationException("Bucket request without a bucket.");

            if (request.Method == "HEAD") await HandleExistsAsync(request, bucketName).ConfigureAwait(false);
            else if (request.Method == "GET" && request.HasQuery("list-type")) await HandleListAsync(request, bucketName).ConfigureAwait(false);
            else if (request.Method == "POST" && request.HasQuery("delete")) await HandleDeleteMultipleAsync(request, bucketName, cancellationToken).ConfigureAwait(false);
            else if (request.Method == "PUT") await HandleWriteAsync(request, bucketName, cancellationToken).ConfigureAwait(false);
            else if (request.Method == "DELETE") await HandleDeleteAsync(request, bucketName).ConfigureAwait(false);
            else return false;

            return true;
        }

        private async Task HandleExistsAsync(S3LiteSyntheticRequest request, string bucketName)
        {
            if (_Store.BucketExists(bucketName))
                await S3LiteSyntheticResponder.WriteAsync(request.Response, 200, "application/xml", Array.Empty<byte>(), false, null).ConfigureAwait(false);
            else
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchBucket, "/" + bucketName, sendBody: false).ConfigureAwait(false);
        }

        private async Task HandleListAsync(S3LiteSyntheticRequest request, string bucketName)
        {
            string? prefix = request.QueryValue("prefix");
            string? delimiter = request.QueryValue("delimiter");
            string? marker = request.QueryValue("marker");
            string? maxKeysText = request.QueryValue("max-keys");
            int maxKeys = maxKeysText != null && Int32.TryParse(maxKeysText, out int parsedMaxKeys) ? parsedMaxKeys : 1000;
            string? continuationToken = request.QueryValue("continuation-token");
            Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            ListBucketResult? result = _Store.Read<ListBucketResult?>(buckets =>
            {
                if (!buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null) return null;

                List<S3LiteSyntheticObject> filteredObjects = bucket.Objects.Values
                    .Where(obj => String.IsNullOrEmpty(prefix) || obj.Key.StartsWith(prefix, StringComparison.Ordinal))
                    .OrderBy(obj => obj.Key, StringComparer.Ordinal)
                    .ToList();

                List<(string SortKey, ObjectMetadata? Metadata, string? CommonPrefix)> entries = new List<(string, ObjectMetadata?, string?)>();
                HashSet<string> commonPrefixes = new HashSet<string>(StringComparer.Ordinal);
                foreach (S3LiteSyntheticObject obj in filteredObjects)
                {
                    if (!String.IsNullOrEmpty(delimiter))
                    {
                        string objectPrefix = prefix ?? "";
                        int delimiterIndex = obj.Key.IndexOf(delimiter, objectPrefix.Length, StringComparison.Ordinal);
                        if (delimiterIndex >= 0)
                        {
                            string commonPrefix = obj.Key.Substring(0, delimiterIndex + delimiter.Length);
                            if (commonPrefixes.Add(commonPrefix)) entries.Add((commonPrefix, null, commonPrefix));
                            continue;
                        }
                    }

                    ObjectMetadata objectMetadata = new ObjectMetadata(obj.Key, obj.LastModifiedUtc, obj.ETag, obj.Data.LongLength, _Store.Owner);
                    entries.Add((obj.Key, objectMetadata, null));
                }

                entries = entries.OrderBy(entry => entry.SortKey, StringComparer.Ordinal).ToList();

                int startIndex = 0;
                if (continuationToken != null)
                {
                    Int32.TryParse(continuationToken, out startIndex);
                }
                else if (!String.IsNullOrEmpty(marker))
                {
                    int markerIndex = entries.FindIndex(entry => String.Equals(entry.SortKey, marker, StringComparison.Ordinal));
                    if (markerIndex >= 0) startIndex = markerIndex + 1;
                }

                List<(string SortKey, ObjectMetadata? Metadata, string? CommonPrefix)> page = entries.Skip(startIndex).Take(maxKeys).ToList();
                bool isTruncated = (startIndex + page.Count) < entries.Count;
                string? nextToken = isTruncated ? (startIndex + page.Count).ToString() : null;

                List<ObjectMetadata> metadata = page
                    .Where(entry => entry.Metadata != null)
                    .Select(entry => entry.Metadata!)
                    .ToList();
                List<CommonPrefixes> prefixes = page
                    .Where(entry => entry.CommonPrefix != null)
                    .Select(entry => new CommonPrefixes(new List<string> { entry.CommonPrefix! }))
                    .ToList();

                headers["x-amz-bucket-region"] = bucket.Region;

                return new ListBucketResult(bucket.Name, metadata, page.Count, maxKeys, prefix, marker, delimiter, isTruncated, nextToken, prefixes, bucket.Region);
            });

            if (result == null)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchBucket, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            await _Responder.SendXmlAsync(request.Response, 200, result, headers).ConfigureAwait(false);
        }

        private async Task HandleWriteAsync(S3LiteSyntheticRequest request, string bucketName, CancellationToken cancellationToken)
        {
            if (!request.HasAuthorization)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.AccessDenied, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            string region = _Store.DefaultRegion;
            byte[] requestBody = await request.ReadBodyAsync(cancellationToken).ConfigureAwait(false);

            if (requestBody.Length > 0)
            {
                try
                {
                    CreateBucketConfiguration configuration = _Responder.Serializer.DeserializeXml<CreateBucketConfiguration>(requestBody);
                    if (configuration != null && !String.IsNullOrWhiteSpace(configuration.LocationConstraint))
                        region = configuration.LocationConstraint;
                }
                catch (Exception)
                {
                    await _Responder.SendErrorAsync(request.Response, ErrorCode.MalformedXML, "/" + bucketName).ConfigureAwait(false);
                    return;
                }
            }

            bool created = _Store.Write<bool>(buckets =>
            {
                if (buckets.ContainsKey(bucketName)) return false;
                buckets.Add(bucketName, new S3LiteSyntheticBucket(bucketName, region));
                return true;
            });

            if (!created)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.BucketAlreadyOwnedByYou, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            await _Responder.SendEmptyAsync(request.Response, 200).ConfigureAwait(false);
        }

        private async Task HandleDeleteAsync(S3LiteSyntheticRequest request, string bucketName)
        {
            if (!request.HasAuthorization)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.AccessDenied, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            ErrorCode? error = _Store.Write<ErrorCode?>(buckets =>
            {
                if (!buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null) return ErrorCode.NoSuchBucket;
                if (bucket.Objects.Count > 0) return ErrorCode.BucketNotEmpty;
                buckets.Remove(bucketName);
                return null;
            });

            if (error != null)
            {
                await _Responder.SendErrorAsync(request.Response, error.Value, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            await _Responder.SendEmptyAsync(request.Response, 204).ConfigureAwait(false);
        }

        private async Task HandleDeleteMultipleAsync(S3LiteSyntheticRequest request, string bucketName, CancellationToken cancellationToken)
        {
            if (!request.HasAuthorization)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.AccessDenied, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            byte[] requestBody = await request.ReadBodyAsync(cancellationToken).ConfigureAwait(false);
            DeleteMultipleRequest deleteRequest;

            try
            {
                deleteRequest = _Responder.Serializer.DeserializeXml<DeleteMultipleRequest>(requestBody);
            }
            catch (Exception)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.MalformedXML, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            DeleteResult? result = _Store.Write<DeleteResult?>(buckets =>
            {
                if (!buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null) return null;

                DeleteResult ret = new DeleteResult();
                foreach (ObjectIdentifier identifier in deleteRequest.Objects)
                {
                    if (identifier == null || String.IsNullOrEmpty(identifier.Key)) continue;

                    if (bucket.Objects.Remove(identifier.Key))
                    {
                        if (!deleteRequest.Quiet) ret.Deleted.Add(new DeletedObject(identifier.Key, identifier.VersionId));
                    }
                    else
                    {
                        ret.Errors.Add(new DeleteError(identifier.Key, ErrorCode.NoSuchKey.ToString(), "The specified key does not exist.", identifier.VersionId));
                    }
                }

                return ret;
            });

            if (result == null)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchBucket, "/" + bucketName).ConfigureAwait(false);
                return;
            }

            await _Responder.SendXmlAsync(request.Response, 200, result, null).ConfigureAwait(false);
        }
    }
}
