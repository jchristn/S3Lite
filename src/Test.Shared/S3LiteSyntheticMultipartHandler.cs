namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Handles the six S3 multipart calls for the synthetic server.  Part data is written to temporary files,
    /// never held in memory, so large and concurrent tests do not distort allocation measurements.
    /// </summary>
    internal sealed class S3LiteSyntheticMultipartHandler
    {
        private readonly S3LiteSyntheticStore _Store;
        private readonly S3LiteSyntheticMultipartStore _Uploads;
        private readonly S3LiteSyntheticResponder _Responder;
        private readonly S3LiteSyntheticRequestLog _Log;

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="store">Bucket and object store.</param>
        /// <param name="uploads">Multipart state.</param>
        /// <param name="responder">Responder.</param>
        /// <param name="log">Request log, for sink-bucket completions.</param>
        internal S3LiteSyntheticMultipartHandler(S3LiteSyntheticStore store, S3LiteSyntheticMultipartStore uploads, S3LiteSyntheticResponder responder, S3LiteSyntheticRequestLog log)
        {
            _Store = store ?? throw new ArgumentNullException(nameof(store));
            _Uploads = uploads ?? throw new ArgumentNullException(nameof(uploads));
            _Responder = responder ?? throw new ArgumentNullException(nameof(responder));
            _Log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <summary>
        /// Handle the request if it is a multipart call.
        /// </summary>
        /// <param name="request">Request.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True when handled.</returns>
        internal async Task<bool> TryHandleAsync(S3LiteSyntheticRequest request, CancellationToken cancellationToken)
        {
            string? bucket = request.BucketName;
            if (bucket == null) return false;
            string? key = request.Key;

            if (String.IsNullOrEmpty(key))
            {
                if (request.Method == "GET" && request.HasQuery("uploads"))
                {
                    await ListUploadsAsync(request, bucket).ConfigureAwait(false);
                    return true;
                }

                return false;
            }

            string? uploadId = request.QueryValue("uploadId");

            if (request.Method == "POST" && request.HasQuery("uploads")) await CreateAsync(request, bucket, key).ConfigureAwait(false);
            else if (uploadId == null) return false;
            else if (request.Method == "PUT" && request.HasQuery("partNumber")) await UploadPartAsync(request, bucket, key, uploadId, cancellationToken).ConfigureAwait(false);
            else if (request.Method == "POST") await CompleteAsync(request, bucket, key, uploadId, cancellationToken).ConfigureAwait(false);
            else if (request.Method == "DELETE") await AbortAsync(request, bucket, key, uploadId).ConfigureAwait(false);
            else if (request.Method == "GET") await ListPartsAsync(request, bucket, key, uploadId).ConfigureAwait(false);
            else return false;

            return true;
        }

        private async Task CreateAsync(S3LiteSyntheticRequest request, string bucket, string key)
        {
            if (!_Store.BucketExists(bucket))
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchBucket, request.Resource, key).ConfigureAwait(false);
                return;
            }

            S3LiteSyntheticUpload upload = _Uploads.Create(bucket, key, request.Request.ContentType ?? "application/octet-stream");
            InitiateMultipartUploadResult result = new InitiateMultipartUploadResult();
            result.Bucket = bucket;
            result.Key = key;
            result.UploadId = upload.UploadId;
            await _Responder.SendXmlAsync(request.Response, 200, result, null).ConfigureAwait(false);
        }

        private async Task UploadPartAsync(S3LiteSyntheticRequest request, string bucket, string key, string uploadId, CancellationToken cancellationToken)
        {
            int partNumber;
            if (!Int32.TryParse(request.QueryValue("partNumber"), NumberStyles.Integer, CultureInfo.InvariantCulture, out partNumber) || partNumber < 1 || partNumber > 10000)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.InvalidArgument, request.Resource, key).ConfigureAwait(false);
                return;
            }

            S3LiteSyntheticUpload? upload = _Uploads.Find(uploadId, bucket, key);
            if (upload == null)
            {
                await DrainAsync(request, cancellationToken).ConfigureAwait(false);
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchUpload, request.Resource, key).ConfigureAwait(false);
                return;
            }

            _Uploads.PartStarted();
            try
            {
                if (_Uploads.FailPartNumber != null && _Uploads.FailPartNumber.Value == partNumber)
                {
                    await DrainAsync(request, cancellationToken).ConfigureAwait(false);
                    await _Responder.SendErrorAsync(request.Response, ErrorCode.InternalError, request.Resource, key).ConfigureAwait(false);
                    return;
                }

                string path = Path.Combine(upload.Directory, partNumber.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N"));
                long size = 0;
                byte[] md5;

                using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5))
                using (FileStream file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                {
                    byte[]? cached = request.CachedBody();
                    if (cached != null)
                    {
                        hash.AppendData(cached);
                        await file.WriteAsync(cached, 0, cached.Length, cancellationToken).ConfigureAwait(false);
                        size = cached.LongLength;
                    }
                    else
                    {
                        byte[] buffer = new byte[81920];
                        while (true)
                        {
                            int read = await request.Request.InputStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                            if (read <= 0) break;
                            hash.AppendData(buffer, 0, read);
                            await file.WriteAsync(buffer, 0, read, cancellationToken).ConfigureAwait(false);
                            size += read;
                        }
                    }

                    md5 = hash.GetHashAndReset();
                }

                if (_Uploads.PartDelay > TimeSpan.Zero) await Task.Delay(_Uploads.PartDelay, cancellationToken).ConfigureAwait(false);

                S3LiteSyntheticPart part = new S3LiteSyntheticPart(partNumber, path, size, md5);
                if (!_Uploads.AddPart(upload, part))
                {
                    await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchUpload, request.Resource, key).ConfigureAwait(false);
                    return;
                }

                Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                headers["ETag"] = "\"" + part.ETag + "\"";
                await _Responder.SendEmptyAsync(request.Response, 200, headers).ConfigureAwait(false);
            }
            finally
            {
                _Uploads.PartFinished();
            }
        }

        private async Task CompleteAsync(S3LiteSyntheticRequest request, string bucket, string key, string uploadId, CancellationToken cancellationToken)
        {
            byte[] body = await request.ReadBodyAsync(cancellationToken).ConfigureAwait(false);

            S3LiteSyntheticUpload? upload = _Uploads.Find(uploadId, bucket, key);
            if (upload == null)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchUpload, request.Resource, key).ConfigureAwait(false);
                return;
            }

            List<CompletedPart> requested;
            try
            {
                requested = _Responder.Serializer.DeserializeXml<CompleteMultipartUpload>(Encoding.UTF8.GetString(body)).Parts;
            }
            catch (Exception)
            {
                requested = new List<CompletedPart>();
            }

            if (requested.Count < 1)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.MalformedXML, request.Resource, key).ConfigureAwait(false);
                return;
            }

            Dictionary<int, S3LiteSyntheticPart> stored = _Uploads.PartsOf(upload).ToDictionary(p => p.PartNumber);
            List<S3LiteSyntheticPart> parts = new List<S3LiteSyntheticPart>();
            ErrorCode? error = null;

            for (int i = 0; i < requested.Count && error == null; i++)
            {
                if (i > 0 && requested[i].PartNumber <= requested[i - 1].PartNumber) error = ErrorCode.InvalidPartOrder;
                else if (!stored.TryGetValue(requested[i].PartNumber, out S3LiteSyntheticPart? part) || part == null) error = ErrorCode.InvalidPart;
                else if (!String.Equals((requested[i].ETag ?? "").Trim('"'), part.ETag, StringComparison.OrdinalIgnoreCase)) error = ErrorCode.InvalidPart;
                else parts.Add(part);
            }

            for (int i = 0; i < parts.Count - 1 && error == null; i++)
            {
                if (parts[i].Size < _Uploads.MinimumPartSize) error = ErrorCode.EntityTooSmall;
            }

            if (error != null)
            {
                await _Responder.SendErrorAsync(request.Response, error.Value, request.Resource, key).ConfigureAwait(false);
                return;
            }

            if (_Uploads.CompleteReturnsError)
            {
                await _Responder.SendErrorWithOkStatusAsync(request.Response, ErrorCode.InternalError, request.Resource, key).ConfigureAwait(false);
                return;
            }

            string etag = MultipartETag(parts);

            if (_Store.IsSinkBucket(bucket))
            {
                await HashIntoLogAsync(parts, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                byte[] data = await ConcatenateAsync(parts, cancellationToken).ConfigureAwait(false);
                bool bucketFound = _Store.Write<bool>(buckets =>
                {
                    if (!buckets.TryGetValue(bucket, out S3LiteSyntheticBucket? b) || b == null) return false;
                    b.Objects[key] = new S3LiteSyntheticObject(key, data, upload.ContentType);
                    return true;
                });

                if (!bucketFound)
                {
                    await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchBucket, request.Resource, key).ConfigureAwait(false);
                    return;
                }
            }

            _Uploads.Remove(uploadId);

            CompleteMultipartUploadResult result = new CompleteMultipartUploadResult();
            result.Location = "/" + bucket + "/" + key;
            result.Bucket = bucket;
            result.Key = key;
            result.ETag = "\"" + etag + "\"";
            await _Responder.SendXmlAsync(request.Response, 200, result, null).ConfigureAwait(false);
        }

        private async Task AbortAsync(S3LiteSyntheticRequest request, string bucket, string key, string uploadId)
        {
            _Uploads.AbortReceived();

            if (_Uploads.FailAbort)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.InternalError, request.Resource, key).ConfigureAwait(false);
                return;
            }

            if (_Uploads.Find(uploadId, bucket, key) == null || !_Uploads.Remove(uploadId))
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchUpload, request.Resource, key).ConfigureAwait(false);
                return;
            }

            await _Responder.SendEmptyAsync(request.Response, 204).ConfigureAwait(false);
        }

        private async Task ListPartsAsync(S3LiteSyntheticRequest request, string bucket, string key, string uploadId)
        {
            S3LiteSyntheticUpload? upload = _Uploads.Find(uploadId, bucket, key);
            if (upload == null)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchUpload, request.Resource, key).ConfigureAwait(false);
                return;
            }

            int marker = ParseInt(request.QueryValue("part-number-marker"), 0);
            int max = ParseInt(request.QueryValue("max-parts"), 1000);
            List<S3LiteSyntheticPart> after = _Uploads.PartsOf(upload).Where(p => p.PartNumber > marker).ToList();
            List<S3LiteSyntheticPart> page = after.Take(max).ToList();

            ListPartsResult result = new ListPartsResult();
            result.Bucket = bucket;
            result.Key = key;
            result.UploadId = uploadId;
            result.PartNumberMarker = marker;
            result.MaxParts = max;
            result.IsTruncated = after.Count > page.Count;
            result.NextPartNumberMarker = page.Count > 0 ? page[page.Count - 1].PartNumber : marker;
            result.Initiator = _Store.Owner;
            result.Owner = _Store.Owner;
            result.StorageClass = "STANDARD";
            foreach (S3LiteSyntheticPart p in page)
            {
                Part part = new Part();
                part.PartNumber = p.PartNumber;
                part.ETag = "\"" + p.ETag + "\"";
                part.Size = p.Size;
                part.LastModified = p.LastModifiedUtc;
                result.Parts.Add(part);
            }

            await _Responder.SendXmlAsync(request.Response, 200, result, null).ConfigureAwait(false);
        }

        private async Task ListUploadsAsync(S3LiteSyntheticRequest request, string bucket)
        {
            if (!_Store.BucketExists(bucket))
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchBucket, request.Resource).ConfigureAwait(false);
                return;
            }

            string? prefix = request.QueryValue("prefix");
            string? keyMarker = request.QueryValue("key-marker");
            string? uploadIdMarker = request.QueryValue("upload-id-marker");
            int max = ParseInt(request.QueryValue("max-uploads"), 1000);

            List<S3LiteSyntheticUpload> after = _Uploads.List(bucket, prefix).Where(u =>
            {
                if (String.IsNullOrEmpty(keyMarker)) return true;
                int cmp = String.CompareOrdinal(u.Key, keyMarker);
                if (cmp > 0) return true;
                return cmp == 0 && !String.IsNullOrEmpty(uploadIdMarker) && String.CompareOrdinal(u.UploadId, uploadIdMarker) > 0;
            }).ToList();
            List<S3LiteSyntheticUpload> page = after.Take(max).ToList();

            ListMultipartUploadsResult result = new ListMultipartUploadsResult();
            result.Bucket = bucket;
            result.Prefix = prefix;
            result.KeyMarker = keyMarker;
            result.UploadIdMarker = uploadIdMarker;
            result.MaxUploads = max;
            result.IsTruncated = after.Count > page.Count;
            if (result.IsTruncated && page.Count > 0)
            {
                result.NextKeyMarker = page[page.Count - 1].Key;
                result.NextUploadIdMarker = page[page.Count - 1].UploadId;
            }

            foreach (S3LiteSyntheticUpload u in page)
            {
                MultipartUpload upload = new MultipartUpload();
                upload.Key = u.Key;
                upload.UploadId = u.UploadId;
                upload.Initiator = _Store.Owner;
                upload.Owner = _Store.Owner;
                upload.StorageClass = "STANDARD";
                upload.Initiated = u.InitiatedUtc;
                result.Uploads.Add(upload);
            }

            await _Responder.SendXmlAsync(request.Response, 200, result, null).ConfigureAwait(false);
        }

        private static string MultipartETag(List<S3LiteSyntheticPart> parts)
        {
            byte[] all = parts.SelectMany(p => p.Md5).ToArray();
            return Convert.ToHexString(MD5.HashData(all)).ToLowerInvariant() + "-" + parts.Count.ToString(CultureInfo.InvariantCulture);
        }

        private static async Task<byte[]> ConcatenateAsync(List<S3LiteSyntheticPart> parts, CancellationToken cancellationToken)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                foreach (S3LiteSyntheticPart part in parts)
                {
                    using (FileStream file = new FileStream(part.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
                    {
                        await file.CopyToAsync(ms, 81920, cancellationToken).ConfigureAwait(false);
                    }
                }

                return ms.ToArray();
            }
        }

        private async Task HashIntoLogAsync(List<S3LiteSyntheticPart> parts, CancellationToken cancellationToken)
        {
            long total = 0;
            byte[] buffer = new byte[81920];

            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                foreach (S3LiteSyntheticPart part in parts)
                {
                    using (FileStream file = new FileStream(part.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true))
                    {
                        while (true)
                        {
                            int read = await file.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                            if (read <= 0) break;
                            hash.AppendData(buffer, 0, read);
                            total += read;
                        }
                    }
                }

                _Log.SinkLength = total;
                _Log.SinkSha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }
        }

        private static async Task DrainAsync(S3LiteSyntheticRequest request, CancellationToken cancellationToken)
        {
            if (request.CachedBody() != null) return;
            await request.Request.InputStream.CopyToAsync(Stream.Null, 81920, cancellationToken).ConfigureAwait(false);
        }

        private static int ParseInt(string? value, int fallback)
        {
            int parsed;
            return Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
        }
    }
}
