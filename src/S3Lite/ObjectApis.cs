namespace S3Lite
{
    using System;
    using RestWrapper;
    using System.Net.Http;
    using System.Net;
    using System.Threading.Tasks;
    using System.Threading;
    using S3Lite.ApiObjects;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Collections.Specialized;
    using System.Text;

    /// <summary>
    /// Amazon S3 object APIs.
    /// </summary>
    public class ObjectApis
    {
        #region Public-Members

        #endregion

        #region Private-Members

        private string _Header = "[S3Object] ";
        private S3Client _Client = null;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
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
        /// <param name="versionId">Version ID.</param>
        /// <param name="headers">Additional headers to add to the request.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Boolean indicating existence.</returns>
        public async Task<bool> ExistsAsync(
            string bucket, 
            string key, 
            string versionId = null, 
            NameValueCollection headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            string header = _Header + "Exists ";

            string url = _Client.BuildUrl(bucket, key, versionId);

            using (OperationScope op = OperationScope.Start(_Client, S3LiteTelemetryNames.OperationHeadObject, "HEAD", bucket, key))
            {
                try
                {
                    using (RestRequest req = _Client.BuildRestRequest(HttpMethod.Head, url))
                    {
                        _Client.Logger?.Invoke(_Header + "HEAD " + url);
                        req.Headers = headers;

                        using (RestResponse resp = await _Client.BuildRestResponse(req, null, token, op).ConfigureAwait(false))
                        {
                            if (resp == null)
                            {
                                _Client.Logger?.Invoke(header + "no response from " + url);
                                throw new WebException(Constants.NoRestResponseExceptionMessage + url);
                            }
                            else if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                            {
                                _Client.Logger?.Invoke(header + resp.StatusCode + " response from " + url);
                                op?.Succeed();
                                return true;
                            }
                            else if (resp.StatusCode == 404)
                            {
                                _Client.Logger?.Invoke(header + resp.StatusCode + " response from " + url);
                                op?.NotFound();
                                return false;
                            }
                            else
                            {
                                _Client.Logger?.Invoke(header + "request failed" + Environment.NewLine + resp.DataAsString);
                                WebException e = _Client.WebExceptionBuilder(resp.StatusCode, url, null, resp.DataAsString);
                                throw e;
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    op?.Fail(e);
                    throw;
                }
            }
        }

        /// <summary>
        /// Get object metadata.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="versionId">Version ID.</param>
        /// <param name="headers">Additional headers to add to the request.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Object metadata.</returns>
        public async Task<ObjectMetadata> GetMetadataAsync(
            string bucket, 
            string key, 
            string versionId = null,
            NameValueCollection headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            string header = _Header + "GetMetadata ";

            string url = _Client.BuildUrl(bucket, key, versionId);

            using (OperationScope op = OperationScope.Start(_Client, S3LiteTelemetryNames.OperationHeadObject, "HEAD", bucket, key))
            {
                try
                {
                    using (RestRequest req = _Client.BuildRestRequest(HttpMethod.Head, url))
                    {
                        _Client.Logger?.Invoke(_Header + "HEAD " + url);
                        req.Headers = headers;

                        using (RestResponse resp = await _Client.BuildRestResponse(req, null, token, op).ConfigureAwait(false))
                        {
                            if (resp == null)
                            {
                                _Client.Logger?.Invoke(header + "no response from " + url);
                                throw new WebException(Constants.NoRestResponseExceptionMessage + url);
                            }
                            else if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                            {
                                _Client.Logger?.Invoke(header + resp.StatusCode + " response from " + url);

                                ObjectMetadata ret = new ObjectMetadata();
                                ret.Key = key;
                                ret.Size = resp.ContentLength != null ? resp.ContentLength.Value : 0;
                                ret.ContentType = resp.ContentType;

                                string etag = resp.Headers.Get("etag");
                                if (!String.IsNullOrEmpty(etag))
                                    ret.ETag = etag;

                                DateTime lastModified;
                                if (Helpers.TryParseLastModified(resp.Headers, out lastModified))
                                    ret.LastModified = lastModified;

                                op?.Succeed();
                                return ret;
                            }
                            else
                            {
                                _Client.Logger?.Invoke(header + "request failed" + Environment.NewLine + resp.DataAsString);
                                WebException e = _Client.WebExceptionBuilder(resp.StatusCode, url, null, resp.DataAsString);
                                throw e;
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    op?.Fail(e);
                    throw;
                }
            }
        }

        /// <summary>
        /// Get object.  The entire object is read into memory; for large objects use
        /// <see cref="GetStreamAsync"/> or <see cref="GetToStreamAsync"/> instead.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="versionId">Version ID.</param>
        /// <param name="headers">Additional headers to add to the request.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Object data.</returns>
        public async Task<byte[]> GetAsync(
            string bucket, 
            string key, 
            string versionId = null,
            NameValueCollection headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            string header = _Header + "Get ";

            string url = _Client.BuildUrl(bucket, key, versionId);

            using (OperationScope op = OperationScope.Start(_Client, S3LiteTelemetryNames.OperationGetObject, "GET", bucket, key))
            {
                try
                {
                    using (RestRequest req = _Client.BuildRestRequest(HttpMethod.Get, url))
                    {
                        _Client.Logger?.Invoke(_Header + "GET " + url);
                        req.Headers = headers;

                        using (RestResponse resp = await _Client.BuildRestResponse(req, null, token, op).ConfigureAwait(false))
                        {
                            if (resp == null)
                            {
                                _Client.Logger?.Invoke(header + "no response from " + url);
                                throw new WebException(Constants.NoRestResponseExceptionMessage + url);
                            }
                            else if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                            {
                                _Client.Logger?.Invoke(header + resp.StatusCode + " response from " + url);
                                byte[] data;
                                using (StageScope stage = op?.StartStage(S3LiteTelemetryNames.StageResponse))
                                {
                                    try
                                    {
                                        data = resp.DataAsBytes;
                                    }
                                    catch (Exception e)
                                    {
                                        stage?.Fail(e);
                                        throw;
                                    }
                                }
                                op?.Succeed();
                                return data;
                            }
                            else
                            {
                                _Client.Logger?.Invoke(header + "request failed" + Environment.NewLine + resp.DataAsString);
                                WebException e = _Client.WebExceptionBuilder(resp.StatusCode, url, null, resp.DataAsString);
                                throw e;
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    op?.Fail(e);
                    throw;
                }
            }
        }

        /// <summary>
        /// Write object from a byte array.  For large objects use the <see cref="Stream"/> overload of
        /// <see cref="WriteAsync(string, string, Stream, long, string, string, NameValueCollection, CancellationToken)"/> instead.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="data">Data.</param>
        /// <param name="contentType">Content type.</param>
        /// <param name="versionId">Version ID.</param>
        /// <param name="headers">Additional headers to add to the request.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        public async Task WriteAsync(
            string bucket, 
            string key, 
            byte[] data, 
            string contentType = "application/octet-stream",
            string versionId = null,
            NameValueCollection headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (data == null) data = Array.Empty<byte>();

            string header = _Header + "Write ";

            string url = _Client.BuildUrl(bucket, key, versionId);

            using (OperationScope op = OperationScope.Start(_Client, S3LiteTelemetryNames.OperationPutObject, "PUT", bucket, key))
            {
                try
                {
                    using (RestRequest req = _Client.BuildRestRequest(HttpMethod.Put, url))
                    {
                        _Client.Logger?.Invoke(_Header + "PUT " + url);
                        req.Headers = headers;
                        req.ContentType = contentType;

                        using (RestResponse resp = await _Client.BuildRestResponse(req, data, token, op).ConfigureAwait(false))
                        {
                            if (resp == null)
                            {
                                _Client.Logger?.Invoke(header + "no response from " + url);
                                throw new WebException(Constants.NoRestResponseExceptionMessage + url);
                            }
                            else if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                            {
                                _Client.Logger?.Invoke(header + resp.StatusCode + " response from " + url);
                                op?.Succeed();
                                return;
                            }
                            else
                            {
                                _Client.Logger?.Invoke(header + "request failed" + Environment.NewLine + resp.DataAsString);
                                WebException e = _Client.WebExceptionBuilder(resp.StatusCode, url, null, resp.DataAsString);
                                throw e;
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    op?.Fail(e);
                    throw;
                }
            }
        }

        /// <summary>
        /// Write object from a stream without buffering it in memory.
        /// Exactly <paramref name="contentLength"/> bytes are read from <paramref name="data"/>, starting at its current position.
        /// The stream does not need to be seekable, and it is not closed or disposed.
        /// The request is signed with UNSIGNED-PAYLOAD so the stream is read only once; use HTTPS to protect the payload in transit.
        /// A single PUT is limited by S3 to 5 GB.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="data">Readable stream containing the object data.</param>
        /// <param name="contentLength">Number of bytes to read from the stream and upload.  For a seekable stream positioned at the start, use its Length.</param>
        /// <param name="contentType">Content type.</param>
        /// <param name="versionId">Version ID.</param>
        /// <param name="headers">Additional headers to add to the request.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        /// <exception cref="ArgumentNullException">bucket, key, or data is null.</exception>
        /// <exception cref="ArgumentException">data is not readable.</exception>
        /// <exception cref="ArgumentOutOfRangeException">contentLength is negative.</exception>
        /// <exception cref="EndOfStreamException">The stream ended before contentLength bytes were read.</exception>
        public async Task WriteAsync(
            string bucket,
            string key,
            Stream data,
            long contentLength,
            string contentType = "application/octet-stream",
            string versionId = null,
            NameValueCollection headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (!data.CanRead) throw new ArgumentException("The stream must be readable.", nameof(data));
            if (contentLength < 0) throw new ArgumentOutOfRangeException(nameof(contentLength));

            string header = _Header + "WriteStream ";

            string url = _Client.BuildUrl(bucket, key, versionId);

            using (OperationScope op = OperationScope.Start(_Client, S3LiteTelemetryNames.OperationPutObject, "PUT", bucket, key))
            {
                try
                {
                    using (RestRequest req = _Client.BuildRestRequest(HttpMethod.Put, url))
                    {
                        _Client.Logger?.Invoke(_Header + "PUT " + url + " (stream, " + contentLength + " bytes)");
                        req.Headers = headers;
                        req.ContentType = contentType;

                        using (RestResponse resp = await _Client.BuildRestResponse(req, data, contentLength, token, op).ConfigureAwait(false))
                        {
                            if (resp == null)
                            {
                                _Client.Logger?.Invoke(header + "no response from " + url);
                                throw new WebException(Constants.NoRestResponseExceptionMessage + url);
                            }
                            else if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                            {
                                _Client.Logger?.Invoke(header + resp.StatusCode + " response from " + url);
                                op?.Succeed();
                                return;
                            }
                            else
                            {
                                _Client.Logger?.Invoke(header + "request failed" + Environment.NewLine + resp.DataAsString);
                                WebException e = _Client.WebExceptionBuilder(resp.StatusCode, url, null, resp.DataAsString);
                                throw e;
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    op?.Fail(e);
                    throw;
                }
            }
        }

        /// <summary>
        /// Get object as a read-only stream that reads directly from the network, without buffering the object in memory.
        /// The returned stream holds an open HTTP connection: always dispose it when done, even if you did not read to the end.
        /// Object metadata (content length, content type, ETag, headers) is available on the returned stream.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="versionId">Version ID.</param>
        /// <param name="headers">Additional headers to add to the request, for example a Range header.</param>
        /// <param name="token">Cancellation token.  Applies to sending the request and receiving the response headers; pass a token to each read to cancel reads.</param>
        /// <returns>Object stream.  The caller must dispose it.</returns>
        public async Task<S3ObjectStream> GetStreamAsync(
            string bucket,
            string key,
            string versionId = null,
            NameValueCollection headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            string header = _Header + "GetStream ";

            string url = _Client.BuildUrl(bucket, key, versionId);

            OperationScope op = OperationScope.Start(_Client, S3LiteTelemetryNames.OperationGetObject, "GET", bucket, key);
            RestRequest req = null;
            RestResponse resp = null;

            try
            {
                req = _Client.BuildRestRequest(HttpMethod.Get, url);
                _Client.Logger?.Invoke(_Header + "GET " + url + " (stream)");
                req.Headers = headers;

                resp = await _Client.BuildRestResponse(req, null, token, op).ConfigureAwait(false);

                if (resp == null)
                {
                    _Client.Logger?.Invoke(header + "no response from " + url);
                    throw new WebException(Constants.NoRestResponseExceptionMessage + url);
                }
                else if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                {
                    _Client.Logger?.Invoke(header + resp.StatusCode + " response from " + url);
                    op?.Succeed();
                    StageScope stage = op?.StartStage(S3LiteTelemetryNames.StageResponse);
                    return new S3ObjectStream(bucket, key, req, resp, op, stage);
                }
                else
                {
                    string body = resp.DataAsString;
                    _Client.Logger?.Invoke(header + "request failed" + Environment.NewLine + body);
                    WebException e = _Client.WebExceptionBuilder(resp.StatusCode, url, null, body);
                    throw e;
                }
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
        /// <param name="versionId">Version ID.</param>
        /// <param name="headers">Additional headers to add to the request, for example a Range header.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Number of bytes written to the destination stream.</returns>
        /// <exception cref="ArgumentNullException">bucket, key, or destination is null.</exception>
        /// <exception cref="ArgumentException">destination is not writable.</exception>
        public async Task<long> GetToStreamAsync(
            string bucket,
            string key,
            Stream destination,
            string versionId = null,
            NameValueCollection headers = null,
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
        /// <param name="versionId">Version ID.</param>
        /// <param name="headers">Additional headers to add to the request.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Task.</returns>
        public async Task DeleteAsync(
            string bucket, 
            string key, 
            string versionId = null,
            NameValueCollection headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (String.IsNullOrEmpty(key)) throw new ArgumentNullException(nameof(key));

            string header = _Header + "Delete ";

            string url = _Client.BuildUrl(bucket, key, versionId);

            using (OperationScope op = OperationScope.Start(_Client, S3LiteTelemetryNames.OperationDeleteObject, "DELETE", bucket, key))
            {
                try
                {
                    using (RestRequest req = _Client.BuildRestRequest(HttpMethod.Delete, url))
                    {
                        _Client.Logger?.Invoke(_Header + "DELETE " + url);
                        req.Headers = headers;

                        using (RestResponse resp = await _Client.BuildRestResponse(req, null, token, op).ConfigureAwait(false))
                        {
                            if (resp == null)
                            {
                                _Client.Logger?.Invoke(header + "no response from " + url);
                                throw new WebException(Constants.NoRestResponseExceptionMessage + url);
                            }
                            else if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                            {
                                _Client.Logger?.Invoke(header + resp.StatusCode + " response from " + url);
                                op?.Succeed();
                                return;
                            }
                            else
                            {
                                _Client.Logger?.Invoke(header + "request failed" + Environment.NewLine + resp.DataAsString);
                                WebException e = _Client.WebExceptionBuilder(resp.StatusCode, url, null, resp.DataAsString);
                                throw e;
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    op?.Fail(e);
                    throw;
                }
            }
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
        /// <param name="headers">Additional headers to add to the request.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Delete result describing the deleted objects and any per-object errors.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> is null or empty, or when <paramref name="objects"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="objects"/> is empty or contains a null entry or an entry with a null or empty key.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="objects"/> contains more than 1000 entries.</exception>
        /// <exception cref="WebException">Thrown when the request itself fails, for example when the bucket does not exist or access is denied.</exception>
        public async Task<DeleteResult> DeleteMultipleAsync(
            string bucket,
            IEnumerable<ObjectIdentifier> objects,
            bool quiet = false,
            NameValueCollection headers = null,
            CancellationToken token = default)
        {
            if (String.IsNullOrEmpty(bucket)) throw new ArgumentNullException(nameof(bucket));
            if (objects == null) throw new ArgumentNullException(nameof(objects));

            List<ObjectIdentifier> objectList = objects.ToList();
            if (objectList.Count < 1) throw new ArgumentException("At least one object must be supplied.", nameof(objects));
            if (objectList.Count > 1000) throw new ArgumentOutOfRangeException(nameof(objects), "A maximum of 1000 objects may be deleted per request.");

            foreach (ObjectIdentifier obj in objectList)
            {
                if (obj == null) throw new ArgumentException("One or more supplied objects are null.", nameof(objects));
                if (String.IsNullOrEmpty(obj.Key)) throw new ArgumentException("One or more supplied objects have a null or empty key.", nameof(objects));
            }

            token.ThrowIfCancellationRequested();

            string header = _Header + "DeleteMultiple ";

            string url = _Client.BuildUrl(bucket, null, null) + Constants.QueryParameterDelete;

            DeleteMultipleRequest request = new DeleteMultipleRequest(objectList, quiet);
            byte[] body = Encoding.UTF8.GetBytes(_Client.Serializer.SerializeXml(request));
            string contentMd5 = _Client.Md5Base64(body);

            using (OperationScope op = OperationScope.Start(_Client, S3LiteTelemetryNames.OperationDeleteObjects, "POST", bucket, null))
            {
                try
                {
                    using (RestRequest req = _Client.BuildRestRequest(HttpMethod.Post, url))
                    {
                        _Client.Logger?.Invoke(_Header + "POST " + url);

                        if (req.Headers == null) req.Headers = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
                        if (headers != null)
                        {
                            foreach (string key in headers.AllKeys)
                            {
                                req.Headers[key] = headers[key];
                            }
                        }

                        req.Headers[Constants.HeaderContentMd5] = contentMd5;
                        req.ContentType = Constants.ContentTypeXml;

                        using (RestResponse resp = await _Client.BuildRestResponse(req, body, token, op).ConfigureAwait(false))
                        {
                            if (resp == null)
                            {
                                _Client.Logger?.Invoke(header + "no response from " + url);
                                throw new WebException(Constants.NoRestResponseExceptionMessage + url);
                            }
                            else if (resp.StatusCode >= 200 && resp.StatusCode <= 299)
                            {
                                _Client.Logger?.Invoke(header + resp.StatusCode + " response from " + url);
                                DeleteResult result;
                                using (StageScope stage = op?.StartStage(S3LiteTelemetryNames.StageResponse))
                                {
                                    try
                                    {
                                        result = _Client.Serializer.DeserializeXml<DeleteResult>(resp.DataAsString);
                                    }
                                    catch (Exception e)
                                    {
                                        stage?.Fail(e);
                                        throw;
                                    }
                                }
                                S3LiteTelemetry.RecordBatchDelete(op, objectList.Count, result);
                                op?.Succeed();
                                return result;
                            }
                            else
                            {
                                _Client.Logger?.Invoke(header + "request failed" + Environment.NewLine + resp.DataAsString);
                                WebException e = _Client.WebExceptionBuilder(resp.StatusCode, url, null, resp.DataAsString);
                                throw e;
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    op?.Fail(e);
                    throw;
                }
            }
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
        /// <param name="headers">Additional headers to add to the request.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Delete result describing the deleted objects and any per-object errors.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="bucket"/> is null or empty, or when <paramref name="keys"/> is null.</exception>
        /// <exception cref="ArgumentException">Thrown when <paramref name="keys"/> is empty or contains a null or empty key.</exception>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="keys"/> contains more than 1000 entries.</exception>
        /// <exception cref="WebException">Thrown when the request itself fails, for example when the bucket does not exist or access is denied.</exception>
        public async Task<DeleteResult> DeleteMultipleAsync(
            string bucket,
            IEnumerable<string> keys,
            bool quiet = false,
            NameValueCollection headers = null,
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

        #endregion
    }
}
