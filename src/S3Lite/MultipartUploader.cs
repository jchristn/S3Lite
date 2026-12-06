namespace S3Lite
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.IO;
    using System.Linq;
    using System.Net.Http;
    using System.Runtime.ExceptionServices;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Runs one high-level upload: chooses single PUT or multipart, plans the parts, uploads them one at a time or with
    /// bounded concurrency, reports progress, completes the upload, and aborts it on failure.
    /// One instance per upload; not reused.  No retries are performed.
    /// </summary>
    internal sealed class MultipartUploader
    {
        private const long _OneMiB = 1024 * 1024;

        private readonly S3Client _Client;
        private readonly string _Bucket;
        private readonly string _Key;
        private readonly long _ContentLength;
        private readonly string _ContentType;
        private readonly MultipartUploadOptions _Options;
        private readonly NameValueCollection? _Headers;
        private readonly Stream? _Sequential;
        private readonly Func<Stream>? _Factory;
        private long _BytesUploaded = 0;
        private int _PartsCompleted = 0;
        private Exception? _FirstFailure = null;

        /// <summary>
        /// Instantiate.  Exactly one of <paramref name="sequential"/> and <paramref name="factory"/> is supplied.
        /// </summary>
        /// <param name="client">Client.</param>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="contentLength">Object size.</param>
        /// <param name="contentType">Content type.</param>
        /// <param name="options">Options.</param>
        /// <param name="headers">Headers for the CreateMultipartUpload or single PUT request, or null.</param>
        /// <param name="sequential">Stream read once from its current position, or null.</param>
        /// <param name="factory">Factory returning a new seekable stream over the whole content, or null.</param>
        internal MultipartUploader(
            S3Client client,
            string bucket,
            string key,
            long contentLength,
            string contentType,
            MultipartUploadOptions options,
            NameValueCollection? headers,
            Stream? sequential,
            Func<Stream>? factory)
        {
            _Client = client ?? throw new ArgumentNullException(nameof(client));
            _Bucket = bucket;
            _Key = key;
            _ContentLength = contentLength;
            _ContentType = String.IsNullOrEmpty(contentType) ? Constants.ContentTypeOctetStream : contentType;
            _Options = options ?? throw new ArgumentNullException(nameof(options));
            _Headers = headers;
            _Sequential = sequential;
            _Factory = factory;
            if ((sequential == null) == (factory == null)) throw new ArgumentException("Exactly one source must be supplied.");
        }

        /// <summary>
        /// Plan the part size: the configured part size, grown (rounded up to a whole MiB) when the object would
        /// otherwise need more than the maximum part count.
        /// </summary>
        /// <param name="contentLength">Object size.  Minimum is 1.</param>
        /// <param name="options">Options.</param>
        /// <returns>Part size in bytes.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the part size is below the minimum part size, or the object is too large for the maximum part count and 5 GiB parts.</exception>
        internal static long PlanPartSize(long contentLength, MultipartUploadOptions options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (contentLength < 1) throw new ArgumentOutOfRangeException(nameof(contentLength));
            if (options.PartSize < options.MinimumPartSize)
                throw new ArgumentOutOfRangeException(nameof(options), "PartSize (" + options.PartSize + ") must be at least MinimumPartSize (" + options.MinimumPartSize + ").");

            long maxObject = options.MaximumPartCount * MultipartUploadOptions.MaximumPartSize;
            if (contentLength > maxObject)
                throw new ArgumentOutOfRangeException(nameof(contentLength), "The object is " + contentLength + " bytes; the limit for " + options.MaximumPartCount + " parts of at most 5 GiB is " + maxObject + " bytes.");

            long partSize = options.PartSize;
            long needed = (contentLength + options.MaximumPartCount - 1) / options.MaximumPartCount;
            if (needed > partSize)
            {
                partSize = ((needed + _OneMiB - 1) / _OneMiB) * _OneMiB;
                if (partSize > MultipartUploadOptions.MaximumPartSize) partSize = MultipartUploadOptions.MaximumPartSize;
            }

            return partSize;
        }

        /// <summary>
        /// Number of parts for an object and part size.
        /// </summary>
        /// <param name="contentLength">Object size.</param>
        /// <param name="partSize">Part size.</param>
        /// <returns>Part count.</returns>
        internal static int CountParts(long contentLength, long partSize)
        {
            return (int)((contentLength + partSize - 1) / partSize);
        }

        /// <summary>
        /// Run the upload.
        /// </summary>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Upload result.</returns>
        internal async Task<UploadResult> RunAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            if (_ContentLength == 0 || _ContentLength <= _Options.MultipartThreshold)
                return await SinglePutAsync(token).ConfigureAwait(false);

            long partSize = PlanPartSize(_ContentLength, _Options);
            int partCount = CountParts(_ContentLength, partSize);

            using (OperationScope? parent = OperationScope.Start(_Client, S3LiteTelemetryNames.OperationMultipartUpload, HttpMethod.Post.Method, _Bucket, _Key))
            {
                parent?.SetTag(S3LiteTelemetryNames.AttributePartCount, partCount);
                parent?.SetTag(S3LiteTelemetryNames.AttributePartSize, partSize);
                parent?.SetTag(S3LiteTelemetryNames.AttributeObjectSize, _ContentLength);
                parent?.SetTag(S3LiteTelemetryNames.AttributeConcurrency, _Options.MaxConcurrentParts);

                string? uploadId = null;

                try
                {
                    uploadId = await _Client.Multipart.CreateMultipartUploadAsync(_Bucket, _Key, _ContentType, _Headers, token).ConfigureAwait(false);
                    parent?.SetTag(S3LiteTelemetryNames.AttributeUploadId, uploadId);

                    List<CompletedPart> parts = _Options.MaxConcurrentParts > 1
                        ? await UploadConcurrentAsync(uploadId, partSize, partCount, token).ConfigureAwait(false)
                        : await UploadSequentialAsync(uploadId, partSize, partCount, token).ConfigureAwait(false);

                    CompleteMultipartUploadResult complete = await _Client.Multipart.CompleteMultipartUploadAsync(
                        _Bucket, _Key, uploadId, parts, null, token).ConfigureAwait(false);

                    parent?.Succeed();

                    UploadResult result = new UploadResult();
                    result.Bucket = _Bucket;
                    result.Key = _Key;
                    result.ETag = complete.ETag;
                    result.Size = _ContentLength;
                    result.IsMultipart = true;
                    result.UploadId = uploadId;
                    result.PartCount = partCount;
                    result.PartSize = partSize;
                    return result;
                }
                catch (Exception e)
                {
                    if (uploadId != null)
                    {
                        e.Data["UploadId"] = uploadId;
                        if (_Options.AbortOnFailure)
                        {
                            bool aborted = await TryAbortAsync(uploadId, e).ConfigureAwait(false);
                            parent?.SetTag(S3LiteTelemetryNames.AttributeAborted, aborted);
                        }
                    }

                    parent?.Fail(e);
                    throw;
                }
            }
        }

        private async Task<UploadResult> SinglePutAsync(CancellationToken token)
        {
            Stream? opened = null;

            try
            {
                Stream source = _Sequential ?? (opened = OpenAt(0));

                S3RequestOptions options = new S3RequestOptions(S3LiteTelemetryNames.OperationPutObject, HttpMethod.Put, _Client.Urls.Build(_Bucket, _Key));
                options.Bucket = _Bucket;
                options.Key = _Key;
                options.Headers = _Headers;
                options.ContentType = _ContentType;
                options.Stream = source;
                options.ContentLength = _ContentLength;
                options.LogHeader = "[S3Multipart] Put ";

                string? etag = await _Client.Executor.ExecuteAsync<string?>(
                    options,
                    (resp, op) => resp.Headers.Get(Constants.HeaderETag),
                    null,
                    token).ConfigureAwait(false);

                UploadResult result = new UploadResult();
                result.Bucket = _Bucket;
                result.Key = _Key;
                result.ETag = etag;
                result.Size = _ContentLength;
                result.IsMultipart = false;
                result.PartCount = 1;
                result.PartSize = _ContentLength;
                return result;
            }
            finally
            {
                opened?.Dispose();
            }
        }

        private async Task<List<CompletedPart>> UploadSequentialAsync(string uploadId, long partSize, int partCount, CancellationToken token)
        {
            List<CompletedPart> parts = new List<CompletedPart>(partCount);

            for (int partNumber = 1; partNumber <= partCount; partNumber++)
            {
                token.ThrowIfCancellationRequested();
                parts.Add(await UploadOneAsync(uploadId, partNumber, partSize, partCount, token).ConfigureAwait(false));
            }

            return parts;
        }

        private async Task<List<CompletedPart>> UploadConcurrentAsync(string uploadId, long partSize, int partCount, CancellationToken token)
        {
            List<Task<CompletedPart>> tasks = new List<Task<CompletedPart>>(partCount);

            using (CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (SemaphoreSlim slots = new SemaphoreSlim(_Options.MaxConcurrentParts, _Options.MaxConcurrentParts))
            {
                try
                {
                    for (int partNumber = 1; partNumber <= partCount; partNumber++)
                    {
                        await slots.WaitAsync(linked.Token).ConfigureAwait(false);
                        tasks.Add(RunSlotAsync(uploadId, partNumber, partSize, partCount, slots, linked));
                    }
                }
                catch (OperationCanceledException e)
                {
                    // A part failed (which cancels the linked token) or the caller cancelled.
                    Interlocked.CompareExchange(ref _FirstFailure, e, null);
                }

                try
                {
                    await Task.WhenAll(tasks).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // The first failure is captured in _FirstFailure and rethrown below.
                }
            }

            Exception? failure = Volatile.Read(ref _FirstFailure);
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();

            return tasks.Select(t => t.Result).ToList();
        }

        private async Task<CompletedPart> RunSlotAsync(string uploadId, int partNumber, long partSize, int partCount, SemaphoreSlim slots, CancellationTokenSource linked)
        {
            try
            {
                return await UploadOneAsync(uploadId, partNumber, partSize, partCount, linked.Token).ConfigureAwait(false);
            }
            catch (Exception e)
            {
                // Record the first failure before cancelling the other parts, so their cancellations do not replace it.
                Interlocked.CompareExchange(ref _FirstFailure, e, null);

                try
                {
                    linked.Cancel();
                }
                catch (ObjectDisposedException)
                {
                }

                throw;
            }
            finally
            {
                slots.Release();
            }
        }

        private async Task<CompletedPart> UploadOneAsync(string uploadId, int partNumber, long partSize, int partCount, CancellationToken token)
        {
            long offset = (partNumber - 1) * partSize;
            long length = Math.Min(partSize, _ContentLength - offset);
            CompletedPart part;

            if (_Sequential != null)
            {
                part = await _Client.Multipart.UploadPartAsync(_Bucket, _Key, uploadId, partNumber, _Sequential, length, null, token).ConfigureAwait(false);
            }
            else
            {
                using (Stream stream = OpenAt(offset))
                {
                    part = await _Client.Multipart.UploadPartAsync(_Bucket, _Key, uploadId, partNumber, stream, length, null, token).ConfigureAwait(false);
                }
            }

            long uploaded = Interlocked.Add(ref _BytesUploaded, length);
            int completed = Interlocked.Increment(ref _PartsCompleted);
            ReportProgress(uploadId, uploaded, completed, partCount, partNumber);
            return part;
        }

        private Stream OpenAt(long offset)
        {
            if (_Factory == null) throw new InvalidOperationException("No stream factory was supplied.");

            Stream? stream = _Factory();
            if (stream == null) throw new ArgumentException("The stream factory returned null.", "streamFactory");

            if (!stream.CanRead || !stream.CanSeek)
            {
                stream.Dispose();
                throw new ArgumentException("The stream factory must return a readable, seekable stream.", "streamFactory");
            }

            stream.Seek(offset, SeekOrigin.Begin);
            return stream;
        }

        private void ReportProgress(string uploadId, long uploaded, int completed, int partCount, int partNumber)
        {
            IProgress<MultipartUploadProgress>? progress = _Options.Progress;
            if (progress == null) return;

            try
            {
                progress.Report(new MultipartUploadProgress(uploadId, uploaded, _ContentLength, completed, partCount, partNumber));
            }
            catch (Exception e)
            {
                _Client.Logger?.Invoke("[S3Multipart] progress callback failed: " + e.Message);
            }
        }

        private async Task<bool> TryAbortAsync(string uploadId, Exception original)
        {
            try
            {
                using (CancellationTokenSource cts = new CancellationTokenSource(_Options.AbortTimeout))
                {
                    await _Client.Multipart.AbortMultipartUploadAsync(_Bucket, _Key, uploadId, null, cts.Token).ConfigureAwait(false);
                }

                return true;
            }
            catch (Exception abortFailure)
            {
                _Client.Logger?.Invoke("[S3Multipart] abort of upload " + uploadId + " failed: " + abortFailure.Message);
                original.Data["AbortException"] = abortFailure;
                return false;
            }
        }
    }
}
