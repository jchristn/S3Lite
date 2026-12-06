namespace S3Lite
{
    using System;
    using System.IO;
    using System.Net;
    using System.Xml;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Builds the WebException thrown for failed S3 requests, parsing the S3 Error document when present.
    /// Thread safe when the owning client's Logger and Serializer are.
    /// </summary>
    internal sealed class S3ErrorBuilder
    {
        private readonly S3Client _Client;
        private readonly string _Header = "[S3Lite] ";

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="client">Owning client.</param>
        internal S3ErrorBuilder(S3Client client)
        {
            _Client = client ?? throw new ArgumentNullException(nameof(client));
        }

        /// <summary>
        /// Build a WebException for a failed request.  Data keys: StatusCode, URL, RequestBody, ResponseBody, and when
        /// present in the S3 Error document, Key, VersionId, RequestId, Resource, and ErrorCode.
        /// </summary>
        /// <param name="statusCode">HTTP status code.  When null (no response), a WebException is thrown instead of returned.</param>
        /// <param name="url">Request URL.</param>
        /// <param name="reqBody">Request body, may be null.</param>
        /// <param name="respBody">Response body, may be null.</param>
        /// <returns>WebException.</returns>
        internal WebException Build(int? statusCode, string url, string? reqBody, string? respBody)
        {
            string statusStr = statusCode != null ? statusCode.Value.ToString() : "(null)";
            _Client.Logger?.Invoke(_Header + "creating web exception for status " + statusStr + " URL " + url);

            if (statusCode == null) throw new WebException(MessageFromStatusCode(null, url));

            string message = MessageFromStatusCode(statusCode, url);
            string? key = null;
            string? versionId = null;
            string? requestId = null;
            string? resource = null;
            string? errorCode = null;

            if (respBody != null && respBody.Length > 0)
            {
                try
                {
                    Error error = _Client.Serializer.DeserializeXml<Error>(respBody);
                    message = error.Message;
                    key = error.Key;
                    versionId = error.VersionId;
                    requestId = error.RequestId;
                    resource = error.Resource;
                    errorCode = error.Code.ToString();
                }
                catch (Exception e)
                {
                    _Client.Logger?.Invoke(_Header + "unable to deserialize error response body" + Environment.NewLine + e.ToString());
                }
            }

            WebException ret = new WebException(message);
            ret.Data.Add("StatusCode", statusCode);
            ret.Data.Add("URL", url);
            ret.Data.Add("RequestBody", reqBody);
            ret.Data.Add("ResponseBody", respBody);

            if (!String.IsNullOrEmpty(key)) ret.Data.Add("Key", key);
            if (!String.IsNullOrEmpty(versionId)) ret.Data.Add("VersionId", versionId);
            if (!String.IsNullOrEmpty(requestId)) ret.Data.Add("RequestId", requestId);
            if (!String.IsNullOrEmpty(resource)) ret.Data.Add("Resource", resource);
            if (!String.IsNullOrEmpty(errorCode)) ret.Data.Add("ErrorCode", errorCode);

            return ret;
        }

        /// <summary>
        /// Determine whether a response body is an S3 Error document.  CompleteMultipartUpload can return HTTP 200
        /// with an Error body when the failure happens after the server has started sending the response.
        /// </summary>
        /// <param name="body">Response body, may be null.</param>
        /// <returns>True when the first element of the body is named Error.</returns>
        internal static bool IsErrorDocument(string? body)
        {
            if (body == null || body.Length == 0) return false;

            try
            {
                using (StringReader sr = new StringReader(body))
                using (XmlReader reader = XmlReader.Create(sr, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, IgnoreWhitespace = true, IgnoreComments = true }))
                {
                    while (reader.Read())
                    {
                        if (reader.NodeType == XmlNodeType.Element) return String.Equals(reader.LocalName, "Error", StringComparison.Ordinal);
                    }
                }
            }
            catch (XmlException)
            {
                return false;
            }

            return false;
        }

        private static string MessageFromStatusCode(int? statusCode, string url)
        {
            // https://docs.aws.amazon.com/AmazonS3/latest/API/ErrorResponses.html#ErrorCodeList

            if (statusCode == null) return "Unable to connect to the specified URL: " + url + ".";

            switch (statusCode.Value)
            {
                case 301:
                    return "The resource at the following URL has permanently moved: " + url;
                case 304:
                    return "The resource at the following URL has not been modified: " + url;
                case 307:
                    return "The resource at the following URL has moved temporarily: " + url;
                case 400:
                    return "The request to the following URL was invalid: " + url;
                case 401:
                    return "The request to the following URL was not authorized: " + url;
                case 403:
                    return "The request to the following URL was forbidden: " + url;
                case 404:
                    return "The resource at the following URL was not found: " + url;
                case 405:
                    return "The specified method was not allowed for the following URL: " + url;
                case 409:
                    return "The requested operation at the following URL could not be completed due to conflict: " + url;
                case 411:
                    return "The request operation at the following URL failed due to a lack of a supplied length: " + url;
                case 412:
                    return "A precondition failed for the request direct at the following URL: " + url;
                case 416:
                    return "The requested range could not be satisfied for the following URL: " + url;
                case 500:
                    return "An internal server error was encountered while handling the request for URL: " + url;
                case 501:
                    return "A supplied header implies functionality that is not implemented for URL: " + url;
                case 503:
                    return "Either the service is unavailable or your request rate must decrease for URL: " + url;
                case 507:
                    return "Insufficient storage is available to satisfy the request to URL: " + url;
                default:
                    return "An unknown HTTP status code of " + statusCode.Value + " was returned for URL: " + url;
            }
        }
    }
}
