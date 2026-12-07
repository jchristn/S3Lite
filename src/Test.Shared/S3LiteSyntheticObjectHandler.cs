namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Security.Cryptography;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Handles object requests for the synthetic server: GET and HEAD (including Range and generated objects), PUT
    /// (including sink buckets), and DELETE.  Thread safe.
    /// </summary>
    internal sealed class S3LiteSyntheticObjectHandler
    {
        private readonly S3LiteSyntheticStore _Store;
        private readonly S3LiteSyntheticResponder _Responder;
        private readonly S3LiteSyntheticRequestLog _Log;

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="store">Store.</param>
        /// <param name="responder">Responder.</param>
        /// <param name="log">Request log, updated by sink uploads.</param>
        internal S3LiteSyntheticObjectHandler(S3LiteSyntheticStore store, S3LiteSyntheticResponder responder, S3LiteSyntheticRequestLog log)
        {
            _Store = store ?? throw new ArgumentNullException(nameof(store));
            _Responder = responder ?? throw new ArgumentNullException(nameof(responder));
            _Log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <summary>
        /// Handle a request whose path names an object.
        /// </summary>
        /// <param name="request">Request.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>True if handled; false if the method is not an object operation.</returns>
        internal async Task<bool> TryHandleAsync(S3LiteSyntheticRequest request, CancellationToken cancellationToken)
        {
            string bucketName = request.BucketName ?? throw new InvalidOperationException("Object request without a bucket.");
            string key = request.Key ?? throw new InvalidOperationException("Object request without a key.");

            if (request.Method == "GET" || request.Method == "HEAD") await HandleGetAsync(request, bucketName, key, request.Method == "HEAD").ConfigureAwait(false);
            else if (request.Method == "PUT") await HandleWriteAsync(request, bucketName, key, cancellationToken).ConfigureAwait(false);
            else if (request.Method == "DELETE") await HandleDeleteAsync(request, bucketName, key).ConfigureAwait(false);
            else return false;

            return true;
        }

        private async Task HandleGetAsync(S3LiteSyntheticRequest request, string bucketName, string key, bool headOnly)
        {
            long generatedLength;
            if (_Store.TryGetGeneratedObject(bucketName, key, out generatedLength))
            {
                await SendGeneratedObjectAsync(request, bucketName, key, generatedLength, headOnly).ConfigureAwait(false);
                return;
            }

            ErrorCode? error = null;
            byte[] payload = Array.Empty<byte>();
            string? contentType = null;
            Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            _Store.Read<bool>(buckets =>
            {
                if (!buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                {
                    error = ErrorCode.NoSuchBucket;
                }
                else if (!bucket.Objects.TryGetValue(key, out S3LiteSyntheticObject? obj) || obj == null)
                {
                    error = ErrorCode.NoSuchKey;
                }
                else
                {
                    headers["ETag"] = "\"" + obj.ETag + "\"";
                    headers["x-amz-meta-s3b-last-modified"] = obj.LastModifiedUtc.ToString("o");
                    headers["x-amz-bucket-region"] = bucket.Region;
                    contentType = obj.ContentType;
                    payload = (byte[])obj.Data.Clone();
                }

                return true;
            });

            if (error != null)
            {
                await _Responder.SendErrorAsync(request.Response, error.Value, request.Resource, key, sendBody: !headOnly).ConfigureAwait(false);
                return;
            }

            _Store.ApplyRepeatedObjectResponseHeaders(request.Response);

            long rangeStart;
            long rangeEnd;
            int range = S3LiteSyntheticResponder.ParseRange(request.Request.Headers["Range"], payload.LongLength, out rangeStart, out rangeEnd);

            if (range < 0)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.InvalidRange, request.Resource, key, sendBody: !headOnly).ConfigureAwait(false);
                return;
            }

            if (range > 0)
            {
                int sliceLength = (int)(rangeEnd - rangeStart + 1);
                byte[] slice = new byte[sliceLength];
                Array.Copy(payload, rangeStart, slice, 0, sliceLength);
                headers["Content-Range"] = "bytes " + rangeStart.ToString() + "-" + rangeEnd.ToString() + "/" + payload.LongLength.ToString();
                await S3LiteSyntheticResponder.WriteAsync(request.Response, 206, contentType, slice, !headOnly, headers).ConfigureAwait(false);
                return;
            }

            await S3LiteSyntheticResponder.WriteAsync(request.Response, 200, contentType, payload, !headOnly, headers).ConfigureAwait(false);
        }

        private async Task SendGeneratedObjectAsync(S3LiteSyntheticRequest request, string bucketName, string key, long length, bool headOnly)
        {
            long rangeStart;
            long rangeEnd;
            int range = S3LiteSyntheticResponder.ParseRange(request.Request.Headers["Range"], length, out rangeStart, out rangeEnd);

            if (range < 0)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.InvalidRange, request.Resource, key, sendBody: !headOnly).ConfigureAwait(false);
                return;
            }

            long start = range > 0 ? rangeStart : 0;
            long count = range > 0 ? (rangeEnd - rangeStart + 1) : length;

            HttpListenerResponse response = request.Response;
            response.StatusCode = range > 0 ? 206 : 200;
            response.ContentType = "application/octet-stream";
            response.Headers["ETag"] = "\"generated-" + length.ToString() + "\"";
            response.Headers["x-amz-meta-s3b-last-modified"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc).ToString("o");
            if (range > 0) response.Headers["Content-Range"] = "bytes " + rangeStart.ToString() + "-" + rangeEnd.ToString() + "/" + length.ToString();
            S3LiteSyntheticResponder.SetBodyFraming(response, count, !headOnly);

            if (headOnly || count == 0) return;

            byte[] buffer = new byte[65536];
            long sent = 0;

            try
            {
                while (sent < count)
                {
                    int chunk = (int)Math.Min(buffer.Length, count - sent);
                    S3LitePatternStream.Fill(buffer, 0, chunk, start + sent);
                    await response.OutputStream.WriteAsync(buffer, 0, chunk).ConfigureAwait(false);
                    sent += chunk;
                }
            }
            catch (HttpListenerException)
            {
                // Client disconnected before reading the whole object.
            }
            catch (IOException)
            {
                // Client disconnected before reading the whole object.
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private async Task HandleWriteAsync(S3LiteSyntheticRequest request, string bucketName, string key, CancellationToken cancellationToken)
        {
            if (!request.HasAuthorization)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.AccessDenied, request.Resource, key).ConfigureAwait(false);
                return;
            }

            if (_Store.IsSinkBucket(bucketName))
            {
                await HandleSinkWriteAsync(request, cancellationToken).ConfigureAwait(false);
                return;
            }

            byte[] requestBody = await request.ReadBodyAsync(cancellationToken).ConfigureAwait(false);
            string contentType = request.Request.ContentType ?? "application/octet-stream";

            string? etag = null;
            bool bucketFound = _Store.Write<bool>(buckets =>
            {
                if (!buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null) return false;

                if (bucket.Objects.TryGetValue(key, out S3LiteSyntheticObject? existing) && existing != null)
                {
                    existing.Update(requestBody, contentType);
                    etag = existing.ETag;
                }
                else
                {
                    S3LiteSyntheticObject created = new S3LiteSyntheticObject(key, requestBody, contentType);
                    bucket.Objects.Add(key, created);
                    etag = created.ETag;
                }

                return true;
            });

            if (!bucketFound)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchBucket, request.Resource, key).ConfigureAwait(false);
                return;
            }

            Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            headers["ETag"] = "\"" + etag + "\"";
            await _Responder.SendEmptyAsync(request.Response, 200, headers).ConfigureAwait(false);
        }

        private async Task HandleSinkWriteAsync(S3LiteSyntheticRequest request, CancellationToken cancellationToken)
        {
            long total = 0;

            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                byte[]? cached = request.CachedBody();
                if (cached != null)
                {
                    hash.AppendData(cached);
                    total = cached.LongLength;
                }
                else
                {
                    byte[] buffer = new byte[81920];

                    while (true)
                    {
                        int read = await request.Request.InputStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false);
                        if (read <= 0) break;
                        hash.AppendData(buffer, 0, read);
                        total += read;
                    }
                }

                _Log.SinkLength = total;
                _Log.SinkSha256 = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }

            await _Responder.SendEmptyAsync(request.Response, 200).ConfigureAwait(false);
        }

        private async Task HandleDeleteAsync(S3LiteSyntheticRequest request, string bucketName, string key)
        {
            if (!request.HasAuthorization)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.AccessDenied, request.Resource, key).ConfigureAwait(false);
                return;
            }

            bool bucketFound = _Store.Write<bool>(buckets =>
            {
                if (!buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null) return false;
                bucket.Objects.Remove(key);
                return true;
            });

            if (!bucketFound)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.NoSuchBucket, request.Resource, key).ConfigureAwait(false);
                return;
            }

            await _Responder.SendEmptyAsync(request.Response, 204).ConfigureAwait(false);
        }
    }
}
