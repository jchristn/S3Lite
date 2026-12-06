namespace S3Lite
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
    using RestWrapper;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Amazon S3 object APIs.
    /// Thread safe: methods may be called concurrently.  Caller-supplied header collections are copied and never modified.
    /// </summary>
    public class ObjectApis
    {
        #region Private-Members

        private readonly string _Header = "[S3Object] ";
        private readonly S3Client _Client;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="client">S3 client.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="client"/> is null.</exception>
        public ObjectApis(S3Client client)
        {
            _Client = client ?? throw new ArgumentNullException(nameof(client));
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Check object existence.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="versionId">Version ID, or null for the current version.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>True if the object exists, false if the server returned 404.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> or <paramref name="key"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails with a status other than 404, or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<bool> ExistsAsync(
            string bucket,
            string key,
            string? versionId = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationHeadObject, HttpMethod.Head, bucket, key, versionId, headers, "Exists ");
            return await _Client.Executor.ExecuteAsync<bool>(options, (resp, op) => true, () => false, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Get object metadata.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="versionId">Version ID, or null for the current version.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Object metadata.  Never null.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> or <paramref name="key"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails (including 404) or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<ObjectMetadata> GetMetadataAsync(
            string bucket,
            string key,
            string? versionId = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationHeadObject, HttpMethod.Head, bucket, key, versionId, headers, "GetMetadata ");
            return await _Client.Executor.ExecuteAsync<ObjectMetadata>(options, (resp, op) => BuildMetadata(key, resp), null, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Get object.  The entire object is read into memory; for large objects use
        /// <see cref="GetStreamAsync"/> or <see cref="GetToStreamAsync"/> instead.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="versionId">Version ID, or null for the current version.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Object data.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> or <paramref name="key"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<byte[]> GetAsync(
            string bucket,
            string key,
            string? versionId = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationGetObject, HttpMethod.Get, bucket, key, versionId, headers, "Get ");
            return await _Client.Executor.ExecuteAsync<byte[]>(
                options,
                (resp, op) => S3RequestExecutor.ReadResponse<byte[]>(op, () => resp.DataAsBytes),
                null,
                token).ConfigureAwait(false);
        }

        /// <summary>
        /// Write object from a byte array.  For large objects use the <see cref="Stream"/> overload of
        /// <see cref="WriteAsync(string, string, Stream, long, string, string, NameValueCollection, CancellationToken)"/>,
        /// or <see cref="MultipartApis.UploadAsync"/> for objects over 5 GB.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="data">Data.  Null writes an empty object.</param>
        /// <param name="contentType">Content type.  Default is application/octet-stream.</param>
        /// <param name="versionId">Version ID, or null.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> or <paramref name="key"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task WriteAsync(
            string bucket,
            string key,
            byte[] data,
            string contentType = "application/octet-stream",
            string? versionId = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (data == null) data = Array.Empty<byte>();

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationPutObject, HttpMethod.Put, bucket, key, versionId, headers, "Write ");
            options.ContentType = contentType;
            options.Data = data;
            await _Client.Executor.ExecuteAsync<bool>(options, (resp, op) => true, null, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Write object from a stream without buffering it in memory.
        /// Exactly <paramref name="contentLength"/> bytes are read from <paramref name="data"/>, starting at its current position.
        /// The stream does not need to be seekable, and it is not closed or disposed.
        /// The request is signed with UNSIGNED-PAYLOAD so the stream is read only once; use HTTPS to protect the payload in transit.
        /// A single PUT is limited by S3 to 5 GB; use <see cref="MultipartApis.UploadAsync"/> for larger objects.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="data">Readable stream containing the object data.</param>
        /// <param name="contentLength">Number of bytes to read from the stream and upload.  Minimum 0.  For a seekable stream positioned at the start, use its Length.</param>
        /// <param name="contentType">Content type.  Default is application/octet-stream.</param>
        /// <param name="versionId">Version ID, or null.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/>, <paramref name="key"/>, or <paramref name="data"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="data"/> is not readable.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="contentLength"/> is negative.</exception>
        /// <exception cref="EndOfStreamException">Thrown when the stream ends before <paramref name="contentLength"/> bytes were read.</exception>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task WriteAsync(
            string bucket,
            string key,
            Stream data,
            long contentLength,
            string contentType = "application/octet-stream",
            string? versionId = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (!data.CanRead) throw new ArgumentException("The stream must be readable.", nameof(data));
            if (contentLength < 0) throw new ArgumentOutOfRangeException(nameof(contentLength));

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationPutObject, HttpMethod.Put, bucket, key, versionId, headers, "WriteStream ");
            options.ContentType = contentType;
            options.Stream = data;
            options.ContentLength = contentLength;
            await _Client.Executor.ExecuteAsync<bool>(options, (resp, op) => true, null, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Get object as a read-only stream that reads directly from the network, without buffering the object in memory.
        /// The returned stream holds an open HTTP connection: always dispose it when done, even if you did not read to the end.
        /// Object metadata (content length, content type, ETag, headers) is available on the returned stream.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="versionId">Version ID, or null for the current version.</param>
        /// <param name="headers">Additional headers to add to the request, for example a Range header, or null.</param>
        /// <param name="token">Cancellation token.  Applies to sending the request and receiving the response headers; pass a token to each read to cancel reads.</param>
        /// <returns>Object stream.  Never null.  The caller must dispose it.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> or <paramref name="key"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<S3ObjectStream> GetStreamAsync(
            string bucket,
            string key,
            string? versionId = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationGetObject, HttpMethod.Get, bucket, key, versionId, headers, "GetStream ");
            OperationScope? op = OperationScope.Start(_Client, options.Operation, options.Method.Method, bucket, key);
            RestRequest? req = null;
            RestResponse? resp = null;

            try
            {
                req = _Client.Executor.CreateRequest(options);
                resp = await _Client.Executor.SendAsync(req, options, token, op).ConfigureAwait(false);

                if (resp == null)
                {
                    _Client.Logger?.Invoke(options.LogHeader + "no response from " + options.Url);
                    throw new WebException(Constants.NoRestResponseExceptionMessage + options.Url);
                }

                if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                {
                    _Client.Logger?.Invoke(options.LogHeader + resp.StatusCode + " response from " + options.Url);
                    op?.Succeed();
                    StageScope? stage = op?.StartStage(S3LiteTelemetryNames.StageResponse);
                    return new S3ObjectStream(bucket, key, req, resp, op, stage);
                }

                string body = resp.DataAsString;
                _Client.Logger?.Invoke(options.LogHeader + "request failed" + Environment.NewLine + body);
                throw _Client.Errors.Build(resp.StatusCode, options.Url, null, body);
            }
            catch (Exception e)
            {
                op?.Fail(e);
                resp?.Dispose();
                req?.Dispose();
                op?.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Get object and copy it into a caller-supplied stream (for example a FileStream), without buffering the object in memory.
        /// The destination stream is written from its current position and is not closed or disposed.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="destination">Writable destination stream.</param>
        /// <param name="versionId">Version ID, or null for the current version.</param>
        /// <param name="headers">Additional headers to add to the request, for example a Range header, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Number of bytes written to the destination stream.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/>, <paramref name="key"/>, or <paramref name="destination"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="destination"/> is not writable.</exception>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="IOException">Thrown when reading the response or writing the destination fails.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<long> GetToStreamAsync(
            string bucket,
            string key,
            Stream destination,
            string? versionId = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (destination == null) throw new ArgumentNullException(nameof(destination));
            if (!destination.CanWrite) throw new ArgumentException("The destination stream must be writable.", nameof(destination));

            using (S3ObjectStream source = await GetStreamAsync(bucket, key, versionId, headers, token).ConfigureAwait(false))
            {
                byte[] buffer = new byte[_Client.StreamBufferSize];
                long total = 0;

                try
                {
                    while (true)
                    {
                        int read = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                        if (read <= 0) break;
                        await destination.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                        total += read;
                    }
                }
                catch (Exception e)
                {
                    source.Fail(e);
                    throw;
                }

                return total;
            }
        }

        /// <summary>
        /// Delete object.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="versionId">Version ID, or null for the current version.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> or <paramref name="key"/> is null or empty.</exception>
        /// <exception cref="WebException">Thrown when the request fails or no response is received.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task DeleteAsync(
            string bucket,
            string key,
            string? versionId = null,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            S3RequestOptions options = Request(S3LiteTelemetryNames.OperationDeleteObject, HttpMethod.Delete, bucket, key, versionId, headers, "Delete ");
            await _Client.Executor.ExecuteAsync<bool>(options, (resp, op) => true, null, token).ConfigureAwait(false);
        }

        /// <summary>
        /// Delete multiple objects in a single request (batch delete).
        /// Issues an S3 POST to the bucket with the <c>?delete</c> subresource and a Content-MD5 header.
        /// The operation returns HTTP 200 even when some objects fail; inspect
        /// <see cref="DeleteResult.Errors"/> for per-object failures rather than relying on a thrown exception.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="objects">Objects to delete.  Must contain between 1 and 1000 entries, each with a non-empty key.</param>
        /// <param name="quiet">When true, enables quiet mode so the response omits entries for successfully deleted objects and returns only failures.  Default is false.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Delete result describing the deleted objects and any per-object errors.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> is null or empty, or when <paramref name="objects"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="objects"/> is empty or contains a null entry or an entry with a null or empty key.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="objects"/> contains more than 1000 entries.</exception>
        /// <exception cref="WebException">Thrown when the request itself fails, for example when the bucket does not exist or access is denied.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<DeleteResult> DeleteMultipleAsync(
            string bucket,
            IEnumerable<ObjectIdentifier> objects,
            bool quiet = false,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (objects == null) throw new ArgumentNullException(nameof(objects));

            List<ObjectIdentifier> objectList = objects.ToList();
            if (objectList.Count < 1) throw new ArgumentException("At least one object must be supplied.", nameof(objects));
            if (objectList.Count > 1000) throw new ArgumentOutOfRangeException(nameof(objects), "A maximum of 1000 objects may be deleted per request.");

            if (objectList.Any(obj => obj == null)) throw new ArgumentException("One or more supplied objects are null.", nameof(objects));
            if (objectList.Any(obj => String.IsNullOrEmpty(obj.Key))) throw new ArgumentException("One or more supplied objects have a null or empty key.", nameof(objects));

            token.ThrowIfCancellationRequested();

            S3QueryString query = new S3QueryString().AddFlag(Constants.QueryDelete);
            DeleteMultipleRequest request = new DeleteMultipleRequest(objectList, quiet);
            byte[] body = Encoding.UTF8.GetBytes(_Client.Serializer.SerializeXml(request));

            S3RequestOptions options = new S3RequestOptions(S3LiteTelemetryNames.OperationDeleteObjects, HttpMethod.Post, _Client.Urls.BuildWithQuery(bucket, null, query));
            options.Bucket = bucket;
            options.Headers = headers;
            options.RequiredHeaders = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
            options.RequiredHeaders.Add(Constants.HeaderContentMd5, S3Hashing.Md5Base64(body));
            options.ContentType = Constants.ContentTypeXml;
            options.Data = body;
            options.LogHeader = _Header + "DeleteMultiple ";

            return await _Client.Executor.ExecuteAsync<DeleteResult>(
                options,
                (resp, op) =>
                {
                    DeleteResult result = S3RequestExecutor.ReadResponse<DeleteResult>(op, () => _Client.Serializer.DeserializeXml<DeleteResult>(resp.DataAsString));
                    S3LiteTelemetry.RecordBatchDelete(op, objectList.Count, result);
                    return result;
                },
                null,
                token).ConfigureAwait(false);
        }

        /// <summary>
        /// Delete multiple objects in a single request (batch delete) by key.
        /// Convenience overload that targets the current version of each supplied key.
        /// The operation returns HTTP 200 even when some objects fail; inspect
        /// <see cref="DeleteResult.Errors"/> for per-object failures rather than relying on a thrown exception.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="keys">Object keys to delete.  Must contain between 1 and 1000 non-empty keys.</param>
        /// <param name="quiet">When true, enables quiet mode so the response omits entries for successfully deleted objects and returns only failures.  Default is false.</param>
        /// <param name="headers">Additional headers to add to the request, or null.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Delete result describing the deleted objects and any per-object errors.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> is null or empty, or when <paramref name="keys"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="keys"/> is empty or contains a null or empty key.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="keys"/> contains more than 1000 entries.</exception>
        /// <exception cref="WebException">Thrown when the request itself fails, for example when the bucket does not exist or access is denied.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="token"/> is canceled.</exception>
        public async Task<DeleteResult> DeleteMultipleAsync(
            string bucket,
            IEnumerable<string> keys,
            bool quiet = false,
            NameValueCollection? headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (keys == null) throw new ArgumentNullException(nameof(keys));

            List<ObjectIdentifier> objects = new List<ObjectIdentifier>();
            foreach (string key in keys)
            {
                if (String.IsNullOrEmpty(key)) throw new ArgumentException("One or more supplied object keys are null or empty.", nameof(keys));
                objects.Add(new ObjectIdentifier(key));
            }

            return await DeleteMultipleAsync(bucket, objects, quiet, headers, token).ConfigureAwait(false);
        }

        #endregion

        #region Private-Methods

        private S3RequestOptions Request(string operation, HttpMethod method, string bucket, string key, string? versionId, NameValueCollection? headers, string logLabel)
        {
            S3RequestOptions options = new S3RequestOptions(operation, method, _Client.Urls.Build(bucket, key, versionId));
            options.Bucket = bucket;
            options.Key = key;
            options.Headers = headers;
            options.LogHeader = _Header + logLabel;
            return options;
        }

        private static ObjectMetadata BuildMetadata(string key, RestResponse resp)
        {
            ObjectMetadata ret = new ObjectMetadata();
            ret.Key = key;
            ret.Size = resp.ContentLength != null ? resp.ContentLength.Value : 0;
            ret.ContentType = resp.ContentType;

            string? etag = resp.Headers.Get(Constants.HeaderETag);
            if (!String.IsNullOrEmpty(etag)) ret.ETag = etag;

            DateTime lastModified;
            if (Helpers.TryParseLastModified(resp.Headers, out lastModified)) ret.LastModified = lastModified;

            return ret;
        }

        #endregion
    }
}
