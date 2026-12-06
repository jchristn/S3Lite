namespace S3Lite
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Amazon S3 multipart upload APIs.
    /// The low-level calls map one to one onto the S3 multipart operations.  The high-level calls
    /// (<see cref="UploadAsync"/>, <see cref="UploadFileAsync"/>, <see cref="UploadFromFactoryAsync"/>) plan the parts,
    /// upload them, complete the upload, and abort it on failure.
    /// Thread safe: methods may be called concurrently, including <see cref="UploadPartAsync"/> for different parts of
    /// the same upload.  Caller-supplied header collections are copied and never modified.
    /// </summary>
    public class MultipartApis
    {
        #region Private-Members

        private readonly string _Header = "[S3Multipart] ";
        private readonly S3Client _Client;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="client">S3 client.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> is null.</exception>
        public MultipartApis(S3Client client)
        {
            _Client = client ?? throw new ArgumentNullException(nameof(client));
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Start a multipart upload.  Content type and object metadata headers (for example x-amz-meta-*) are supplied
        /// here; they are not sent with the parts.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="contentType">Content type of the final object.  Default is application/octet-stream.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Upload ID.  Never null or empty.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> or <paramref name="key"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails, no response is received, or the response has no upload ID.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<string> CreateMultipartUploadAsync(
            string bucket,
            string key,
            string contentType = "application/octet-stream",
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            S3QueryString query = new S3QueryString().AddFlag(Constants.QueryUploads);
            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationCreateMultipartUpload, HttpMethod.Post, bucket, key, query, headers, "Create ");
            options.ContentType = String.IsNullOrEmpty(contentType) ? Constants.ContentTypeOctetStream : contentType;
            options.Data = Array.Empty<byte>();

            return await _Client.Executor.ExecuteAsync<string>(
                options,
                (resp, op) =>
                {
                    InitiateMultipartUploadResult result = S3RequestExecutor.ReadResponse<InitiateMultipartUploadResult>(
                        op, () => _Client.Serializer.DeserializeXml<InitiateMultipartUploadResult>(resp.DataAsString));
                    string? uploadId = result.UploadId;
                    if (uploadId == null || uploadId.Length == 0)
                        throw new WebException("The server did not return an upload ID for " + options.Url);
                    op?.SetTag(S3LiteTelemetryNames.AttributeUploadId, uploadId);
                    return uploadId;
                },
                null,
                token).ConfigureAwait(false);
        }

        /// <summary>
        /// Upload one part of a multipart upload without buffering it in memory.
        /// Exactly <paramref name="contentLength"/> bytes are read from <paramref name="data"/>, starting at its current
        /// position.  The stream does not need to be seekable, and it is not closed or disposed.
        /// The request is signed with UNSIGNED-PAYLOAD; use HTTPS to protect the payload in transit.
        /// S3 requires every part except the last to be at least 5 MiB, and at most 5 GiB.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="uploadId">Upload ID from <see cref="CreateMultipartUploadAsync"/>.</param>
        /// <param name="partNumber">Part number.  Minimum is 1, maximum is 10000.</param>
        /// <param name="data">Readable stream containing the part data.</param>
        /// <param name="contentLength">Number of bytes to read and upload.  Minimum is 0.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>The completed part, to pass to <see cref="CompleteMultipartUploadAsync"/>.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/>, <paramref name="key"/>, or <paramref name="uploadId"/> is null or empty, or <paramref name="data"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="data"/> is not readable.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="partNumber"/> is outside 1 to 10000 or <paramref name="contentLength"/> is negative.</exception>
        /// <exception cref="EndOfStreamException">Thrown when the stream ends before <paramref name="contentLength"/> bytes were read.</exception>
        /// <exception cref="WebException">Thrown when the request fails, no response is received, or the response has no ETag.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<CompletedPart> UploadPartAsync(
            string bucket,
            string key,
            string uploadId,
            int partNumber,
            Stream data,
            long contentLength,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (String.IsNullOrEmpty(uploadId)) throw new ArgumentNullException(nameof(uploadId));
            if (partNumber < 1 || partNumber > 10000) throw new ArgumentOutOfRangeException(nameof(partNumber), "Part numbers must be between 1 and 10000.");
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (!data.CanRead) throw new ArgumentException("The stream must be readable.", nameof(data));
            if (contentLength < 0) throw new ArgumentOutOfRangeException(nameof(contentLength));

            S3QueryString query = new S3QueryString()
                .Add(Constants.QueryPartNumber, partNumber.ToString(CultureInfo.InvariantCulture))
                .Add(Constants.QueryUploadId, uploadId);
            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationUploadPart, HttpMethod.Put, bucket, key, query, headers, "UploadPart ");
            options.Stream = data;
            options.ContentLength = contentLength;
            options.OnFailure = (op, e) => S3LiteTelemetry.RecordPart(op, false, contentLength);

            return await _Client.Executor.ExecuteAsync<CompletedPart>(
                options,
                (resp, op) =>
                {
                    op?.SetTag(S3LiteTelemetryNames.AttributeUploadId, uploadId);
                    op?.SetTag(S3LiteTelemetryNames.AttributePartNumber, partNumber);
                    string? etag = resp.Headers.Get(Constants.HeaderETag);
                    if (etag == null || etag.Length == 0)
                        throw new WebException("The server did not return an ETag for part " + partNumber + " of " + options.Url);
                    S3LiteTelemetry.RecordPart(op, true, contentLength);
                    return new CompletedPart(partNumber, etag, contentLength);
                },
                null,
                token).ConfigureAwait(false);
        }

        /// <summary>
        /// Complete a multipart upload, assembling the parts into the final object.
        /// Parts are sorted by part number before they are sent.  S3 can report a failure with HTTP 200 and an Error
        /// document; that case is detected and thrown as a WebException like any other failure.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="uploadId">Upload ID from <see cref="CreateMultipartUploadAsync"/>.</param>
        /// <param name="parts">Uploaded parts.  At least one; part numbers must be unique.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Complete result, including the ETag of the new object.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/>, <paramref name="key"/>, or <paramref name="uploadId"/> is null or empty, or <paramref name="parts"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="parts"/> is empty, contains a null entry or an entry without an ETag, or repeats a part number.</exception>
        /// <exception cref="WebException">Thrown when the request fails, no response is received, or the server returns an Error document.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<CompleteMultipartUploadResult> CompleteMultipartUploadAsync(
            string bucket,
            string key,
            string uploadId,
            IEnumerable<CompletedPart> parts,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (String.IsNullOrEmpty(uploadId)) throw new ArgumentNullException(nameof(uploadId));
            if (parts == null) throw new ArgumentNullException(nameof(parts));

            List<CompletedPart> sorted = parts.ToList();
            if (sorted.Count < 1) throw new ArgumentException("At least one part must be supplied.", nameof(parts));
            if (sorted.Any(p => p == null)) throw new ArgumentException("One or more supplied parts are null.", nameof(parts));
            if (sorted.Any(p => String.IsNullOrEmpty(p.ETag))) throw new ArgumentException("One or more supplied parts have no ETag.", nameof(parts));
            sorted = sorted.OrderBy(p => p.PartNumber).ToList();
            for (int i = 1; i < sorted.Count; i++)
            {
                if (sorted[i].PartNumber == sorted[i - 1].PartNumber)
                    throw new ArgumentException("Part number " + sorted[i].PartNumber + " is supplied more than once.", nameof(parts));
            }

            token.ThrowIfCancellationRequested();

            byte[] body = Encoding.UTF8.GetBytes(_Client.Serializer.SerializeXml(new CompleteMultipartUpload(sorted)));
            S3QueryString query = new S3QueryString().Add(Constants.QueryUploadId, uploadId);
            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationCompleteMultipartUpload, HttpMethod.Post, bucket, key, query, headers, "Complete ");
            options.ContentType = Constants.ContentTypeXml;
            options.Data = body;

            return await _Client.Executor.ExecuteAsync<CompleteMultipartUploadResult>(
                options,
                (resp, op) =>
                {
                    op?.SetTag(S3LiteTelemetryNames.AttributeUploadId, uploadId);
                    string respBody = resp.DataAsString;
                    if (S3ErrorBuilder.IsErrorDocument(respBody))
                    {
                        _Client.Logger?.Invoke(options.LogHeader + "server returned an error document with status " + resp.StatusCode);
                        throw _Client.Errors.Build(resp.StatusCode, options.Url, null, respBody);
                    }

                    return S3RequestExecutor.ReadResponse<CompleteMultipartUploadResult>(
                        op, () => _Client.Serializer.DeserializeXml<CompleteMultipartUploadResult>(respBody));
                },
                null,
                token).ConfigureAwait(false);
        }

        /// <summary>
        /// Abort a multipart upload and discard its parts.  Parts that are still being uploaded when the abort is
        /// processed can survive it; abort again or use <see cref="ListMultipartUploadsAsync"/> to check.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="uploadId">Upload ID from <see cref="CreateMultipartUploadAsync"/>.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/>, <paramref name="key"/>, or <paramref name="uploadId"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails (for example NoSuchUpload) or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task AbortMultipartUploadAsync(
            string bucket,
            string key,
            string uploadId,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (String.IsNullOrEmpty(uploadId)) throw new ArgumentNullException(nameof(uploadId));

            S3QueryString query = new S3QueryString().Add(Constants.QueryUploadId, uploadId);
            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationAbortMultipartUpload, HttpMethod.Delete, bucket, key, query, headers, "Abort ");

            await _Client.Executor.ExecuteAsync<bool>(
                options,
                (resp, op) =>
                {
                    op?.SetTag(S3LiteTelemetryNames.AttributeUploadId, uploadId);
                    return true;
                },
                null,
                token).ConfigureAwait(false);
        }

        /// <summary>
        /// List the parts uploaded so far for a multipart upload.  Results are paged: when
        /// <see cref="ListPartsResult.IsTruncated"/> is true, call again with
        /// <see cref="ListPartsResult.NextPartNumberMarker"/> as <paramref name="partNumberMarker"/>.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="uploadId">Upload ID from <see cref="CreateMultipartUploadAsync"/>.</param>
        /// <param name="partNumberMarker">List parts after this part number, or null to start at the first part.  Minimum is 0.</param>
        /// <param name="maxParts">Maximum parts to return.  Default is 1000.  Minimum is 1, maximum is 1000.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>One page of parts.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/>, <paramref name="key"/>, or <paramref name="uploadId"/> is null or empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="partNumberMarker"/> is negative or <paramref name="maxParts"/> is outside 1 to 1000.</exception>
        /// <exception cref="WebException">Thrown when the request fails (for example NoSuchUpload) or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<ListPartsResult> ListPartsAsync(
            string bucket,
            string key,
            string uploadId,
            int? partNumberMarker = null,
            int maxParts = 1000,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (String.IsNullOrEmpty(uploadId)) throw new ArgumentNullException(nameof(uploadId));
            if (partNumberMarker != null && partNumberMarker.Value < 0) throw new ArgumentOutOfRangeException(nameof(partNumberMarker));
            if (maxParts < 1 || maxParts > 1000) throw new ArgumentOutOfRangeException(nameof(maxParts), "maxParts must be between 1 and 1000.");

            S3QueryString query = new S3QueryString()
                .Add(Constants.QueryUploadId, uploadId)
                .Add(Constants.QueryMaxParts, maxParts.ToString(CultureInfo.InvariantCulture));
            if (partNumberMarker != null) query.Add(Constants.QueryPartNumberMarker, partNumberMarker.Value.ToString(CultureInfo.InvariantCulture));

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationListParts, HttpMethod.Get, bucket, key, query, headers, "ListParts ");

            return await _Client.Executor.ExecuteAsync<ListPartsResult>(
                options,
                (resp, op) =>
                {
                    op?.SetTag(S3LiteTelemetryNames.AttributeUploadId, uploadId);
                    return S3RequestExecutor.ReadResponse<ListPartsResult>(op, () => _Client.Serializer.DeserializeXml<ListPartsResult>(resp.DataAsString));
                },
                null,
                token).ConfigureAwait(false);
        }

        /// <summary>
        /// List in-progress multipart uploads in a bucket.  Results are paged: when
        /// <see cref="ListMultipartUploadsResult.IsTruncated"/> is true, call again with
        /// <see cref="ListMultipartUploadsResult.NextKeyMarker"/> and <see cref="ListMultipartUploadsResult.NextUploadIdMarker"/>.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="prefix">Only list uploads for keys that start with this prefix, or null.</param>
        /// <param name="keyMarker">List uploads after this key, or null.</param>
        /// <param name="uploadIdMarker">With <paramref name="keyMarker"/>, list uploads after this upload ID, or null.</param>
        /// <param name="maxUploads">Maximum uploads to return.  Default is 1000.  Minimum is 1, maximum is 1000.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>One page of uploads.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> is null or empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="maxUploads"/> is outside 1 to 1000.</exception>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<ListMultipartUploadsResult> ListMultipartUploadsAsync(
            string bucket,
            string? prefix = null,
            string? keyMarker = null,
            string? uploadIdMarker = null,
            int maxUploads = 1000,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (maxUploads < 1 || maxUploads > 1000) throw new ArgumentOutOfRangeException(nameof(maxUploads), "maxUploads must be between 1 and 1000.");

            S3QueryString query = new S3QueryString()
                .AddFlag(Constants.QueryUploads)
                .Add(Constants.QueryPrefix, prefix)
                .Add(Constants.QueryKeyMarker, keyMarker)
                .Add(Constants.QueryUploadIdMarker, uploadIdMarker)
                .Add(Constants.QueryMaxUploads, maxUploads.ToString(CultureInfo.InvariantCulture));

            S3RequestOptions options = new S3RequestOptions(S3LiteTelemetryNames.OperationListMultipartUploads, HttpMethod.Get, _Client.Urls.BuildWithQuery(bucket, null, query));
            options.Bucket = bucket;
            options.Headers = headers;
            options.LogHeader = _Header + "ListUploads ";

            return await _Client.Executor.ExecuteAsync<ListMultipartUploadsResult>(
                options,
                (resp, op) => S3RequestExecutor.ReadResponse<ListMultipartUploadsResult>(
                    op, () => _Client.Serializer.DeserializeXml<ListMultipartUploadsResult>(resp.DataAsString)),
                null,
                token).ConfigureAwait(false);
        }


        /// <summary>
        /// Upload an object from a stream, using a single PUT for objects at or below
        /// <see cref="MultipartUploadOptions.MultipartThreshold"/> and multipart above it.  Parts are read from the stream in
        /// order, one at a time, and are never buffered in memory; the stream does not need to be seekable and is not
        /// closed or disposed.  For concurrent parts use <see cref="UploadFileAsync"/> or <see cref="UploadFromFactoryAsync"/>.
        /// No retries are performed.  On failure or cancellation the upload is aborted (see <see cref="MultipartUploadOptions.AbortOnFailure"/>)
        /// and the original exception is rethrown.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="data">Readable stream positioned at the start of the content.</param>
        /// <param name="contentLength">Number of bytes to read and upload.  Minimum is 0.</param>
        /// <param name="contentType">Content type.  Default is application/octet-stream.</param>
        /// <param name="options">Upload options, or null for the defaults (16 MiB threshold, 8 MiB parts, one part at a time).</param>
        /// <param name="headers">Additional headers for the CreateMultipartUpload request (or the single PUT), for example x-amz-meta-* metadata, or null.  They are not sent with the parts.</param>
        /// <param name="token">Cancellation token.  Cancelling aborts the upload when <see cref="MultipartUploadOptions.AbortOnFailure"/> is true.</param>
        /// <returns>Upload result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> or <paramref name="key"/> is null or empty, or <paramref name="data"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="data"/> is not readable, or <see cref="MultipartUploadOptions.MaxConcurrentParts"/> is above 1.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="contentLength"/> is negative or too large for the part limits, or the part size is below the minimum part size.</exception>
        /// <exception cref="EndOfStreamException">Thrown when the stream ends before <paramref name="contentLength"/> bytes were read.</exception>
        /// <exception cref="WebException">Thrown when a request fails or no response is received.  When the failure happens after the upload was created, Data["UploadId"] holds the upload ID, and Data["AbortException"] holds the abort failure if the abort also failed.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<UploadResult> UploadAsync(
            string bucket,
            string key,
            Stream data,
            long contentLength,
            string contentType = "application/octet-stream",
            MultipartUploadOptions? options = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (!data.CanRead) throw new ArgumentException("The stream must be readable.", nameof(data));
            if (contentLength < 0) throw new ArgumentOutOfRangeException(nameof(contentLength));
            if (options == null) options = new MultipartUploadOptions();
            if (options.MaxConcurrentParts > 1)
                throw new ArgumentException("MaxConcurrentParts above 1 needs a stream per part; use UploadFileAsync or UploadFromFactoryAsync.", nameof(options));

            MultipartUploader uploader = new MultipartUploader(_Client, bucket, key, contentLength, contentType, options, headers, data, null);
            return await uploader.RunAsync(token).ConfigureAwait(false);
        }

        /// <summary>
        /// Upload a file, using a single PUT for files at or below <see cref="MultipartUploadOptions.MultipartThreshold"/>
        /// and multipart above it.  With <see cref="MultipartUploadOptions.MaxConcurrentParts"/> above 1, parts are
        /// uploaded concurrently, each from its own read-only file handle, so memory use stays flat.
        /// The file must not change during the upload.  No retries are performed.  On failure or cancellation the upload
        /// is aborted (see <see cref="MultipartUploadOptions.AbortOnFailure"/>) and the original exception is rethrown.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="filePath">Path of the file to upload.</param>
        /// <param name="contentType">Content type.  Default is application/octet-stream.</param>
        /// <param name="options">Upload options, or null for the defaults (16 MiB threshold, 8 MiB parts, one part at a time).</param>
        /// <param name="headers">Additional headers for the CreateMultipartUpload request (or the single PUT), for example x-amz-meta-* metadata, or null.  They are not sent with the parts.</param>
        /// <param name="token">Cancellation token.  Cancelling aborts the upload when <see cref="MultipartUploadOptions.AbortOnFailure"/> is true.</param>
        /// <returns>Upload result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/>, <paramref name="key"/>, or <paramref name="filePath"/> is null or empty.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when the file is too large for the part limits, or the part size is below the minimum part size.</exception>
        /// <exception cref="FileNotFoundException">Thrown when the file does not exist.</exception>
        /// <exception cref="IOException">Thrown when the file cannot be read.</exception>
        /// <exception cref="WebException">Thrown when a request fails or no response is received.  When the failure happens after the upload was created, Data["UploadId"] holds the upload ID, and Data["AbortException"] holds the abort failure if the abort also failed.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<UploadResult> UploadFileAsync(
            string bucket,
            string key,
            string filePath,
            string contentType = "application/octet-stream",
            MultipartUploadOptions? options = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (String.IsNullOrEmpty(filePath)) throw new ArgumentNullException(nameof(filePath));

            FileInfo info = new FileInfo(filePath);
            if (!info.Exists) throw new FileNotFoundException("The file to upload does not exist.", filePath);

            string fullPath = info.FullName;
            Func<Stream> factory = () => new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true);

            MultipartUploader uploader = new MultipartUploader(_Client, bucket, key, info.Length, contentType, options ?? new MultipartUploadOptions(), headers, null, factory);
            return await uploader.RunAsync(token).ConfigureAwait(false);
        }

        /// <summary>
        /// Upload an object from a stream factory, using a single PUT for objects at or below
        /// <see cref="MultipartUploadOptions.MultipartThreshold"/> and multipart above it.  The factory is called once per
        /// part (and once for a single PUT); each call must return a new readable, seekable stream over the same content.
        /// S3Lite seeks it to the part's offset and disposes it after the part.  With
        /// <see cref="MultipartUploadOptions.MaxConcurrentParts"/> above 1, parts are uploaded concurrently.
        /// No retries are performed.  On failure or cancellation the upload is aborted (see <see cref="MultipartUploadOptions.AbortOnFailure"/>)
        /// and the original exception is rethrown.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="streamFactory">Returns a new readable, seekable stream over the content on each call.  May be called concurrently.</param>
        /// <param name="contentLength">Number of bytes to upload.  Minimum is 0.</param>
        /// <param name="contentType">Content type.  Default is application/octet-stream.</param>
        /// <param name="options">Upload options, or null for the defaults (16 MiB threshold, 8 MiB parts, one part at a time).</param>
        /// <param name="headers">Additional headers for the CreateMultipartUpload request (or the single PUT), for example x-amz-meta-* metadata, or null.  They are not sent with the parts.</param>
        /// <param name="token">Cancellation token.  Cancelling aborts the upload when <see cref="MultipartUploadOptions.AbortOnFailure"/> is true.</param>
        /// <returns>Upload result.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> or <paramref name="key"/> is null or empty, or <paramref name="streamFactory"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when the factory returns null or a stream that is not readable and seekable.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="contentLength"/> is negative or too large for the part limits, or the part size is below the minimum part size.</exception>
        /// <exception cref="EndOfStreamException">Thrown when a stream ends before its part was read.</exception>
        /// <exception cref="WebException">Thrown when a request fails or no response is received.  When the failure happens after the upload was created, Data["UploadId"] holds the upload ID, and Data["AbortException"] holds the abort failure if the abort also failed.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<UploadResult> UploadFromFactoryAsync(
            string bucket,
            string key,
            Func<Stream> streamFactory,
            long contentLength,
            string contentType = "application/octet-stream",
            MultipartUploadOptions? options = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (streamFactory == null) throw new ArgumentNullException(nameof(streamFactory));
            if (contentLength < 0) throw new ArgumentOutOfRangeException(nameof(contentLength));

            MultipartUploader uploader = new MultipartUploader(_Client, bucket, key, contentLength, contentType, options ?? new MultipartUploadOptions(), headers, null, streamFactory);
            return await uploader.RunAsync(token).ConfigureAwait(false);
        }

        #endregion

        #region Private-Methods

        private S3RequestOptions Request(string operation, HttpMethod method, string bucket, string key, S3QueryString query, NameValueCollection? headers, string logLabel)
        {
            S3RequestOptions options = new S3RequestOptions(operation, method, _Client.Urls.BuildWithQuery(bucket, key, query));
            options.Bucket = bucket;
            options.Key = key;
            options.Headers = headers;
            options.LogHeader = _Header + logLabel;
            return options;
        }

        #endregion
    }
}
