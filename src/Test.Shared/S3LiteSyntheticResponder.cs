namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Net;
    using System.Text;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Writes synthetic server responses: S3 XML documents, S3 Error documents, and raw bodies.
    /// Thread safe.
    /// </summary>
    internal sealed class S3LiteSyntheticResponder
    {
        private readonly SerializationHelper _Serializer = new SerializationHelper();

        /// <summary>
        /// Serializer used for request and response XML.
        /// </summary>
        internal SerializationHelper Serializer
        {
            get
            {
                return _Serializer;
            }
        }

        /// <summary>
        /// Send an S3 Error document.
        /// </summary>
        /// <param name="response">Response.</param>
        /// <param name="errorCode">Error code; determines the status code.</param>
        /// <param name="resource">Resource path.</param>
        /// <param name="key">Key, or null.</param>
        /// <param name="sendBody">False for HEAD responses.</param>
        /// <returns>Task.</returns>
        internal Task SendErrorAsync(HttpListenerResponse response, ErrorCode errorCode, string resource, string? key = null, bool sendBody = true)
        {
            Error error = new Error(errorCode, key, null, Guid.NewGuid().ToString("N"), resource);
            byte[] data = Encoding.UTF8.GetBytes(_Serializer.SerializeXml(error));
            return WriteAsync(response, error.HttpStatusCode, "application/xml", data, sendBody, null);
        }

        /// <summary>
        /// Send an S3 Error document with status 200, the way S3 reports some CompleteMultipartUpload failures.
        /// </summary>
        /// <param name="response">Response.</param>
        /// <param name="errorCode">Error code.</param>
        /// <param name="resource">Resource path.</param>
        /// <param name="key">Key, or null.</param>
        /// <returns>Task.</returns>
        internal Task SendErrorWithOkStatusAsync(HttpListenerResponse response, ErrorCode errorCode, string resource, string? key)
        {
            Error error = new Error(errorCode, key, null, Guid.NewGuid().ToString("N"), resource);
            byte[] data = Encoding.UTF8.GetBytes(_Serializer.SerializeXml(error));
            return WriteAsync(response, 200, "application/xml", data, true, null);
        }

        /// <summary>
        /// Send an XML document.
        /// </summary>
        /// <param name="response">Response.</param>
        /// <param name="statusCode">Status code.</param>
        /// <param name="payload">Object to serialize.</param>
        /// <param name="headers">Extra headers, or null.</param>
        /// <returns>Task.</returns>
        internal Task SendXmlAsync(HttpListenerResponse response, int statusCode, object payload, Dictionary<string, string>? headers)
        {
            byte[] data = Encoding.UTF8.GetBytes(_Serializer.SerializeXml(payload));
            return WriteAsync(response, statusCode, "application/xml", data, true, headers);
        }

        /// <summary>
        /// Send an empty response.
        /// </summary>
        /// <param name="response">Response.</param>
        /// <param name="statusCode">Status code.</param>
        /// <param name="headers">Extra headers, or null.</param>
        /// <returns>Task.</returns>
        internal Task SendEmptyAsync(HttpListenerResponse response, int statusCode, Dictionary<string, string>? headers = null)
        {
            return WriteAsync(response, statusCode, "application/xml", Array.Empty<byte>(), statusCode != 204, headers);
        }

        /// <summary>
        /// Write a response.
        /// </summary>
        /// <param name="response">Response.</param>
        /// <param name="statusCode">Status code.</param>
        /// <param name="contentType">Content type, or null for application/octet-stream.</param>
        /// <param name="data">Body, or null.</param>
        /// <param name="sendBody">False to send only headers (HEAD).</param>
        /// <param name="headers">Extra headers, or null.</param>
        /// <returns>Task.</returns>
        internal static async Task WriteAsync(
            HttpListenerResponse response,
            int statusCode,
            string? contentType,
            byte[]? data,
            bool sendBody,
            Dictionary<string, string>? headers)
        {
            response.StatusCode = statusCode;
            response.ContentType = contentType ?? "application/octet-stream";

            if (headers != null)
            {
                foreach (KeyValuePair<string, string> header in headers)
                {
                    response.Headers[header.Key] = header.Value;
                }
            }

            byte[] payload = data ?? Array.Empty<byte>();
            SetBodyFraming(response, payload.LongLength, sendBody);

            if (sendBody && payload.Length > 0)
            {
                await response.OutputStream.WriteAsync(payload, 0, payload.Length).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Frame the body with Content-Length, or leave it chunked when the server selected chunked transfer encoding
        /// and a body will be sent.  HEAD responses and empty bodies always use Content-Length.
        /// </summary>
        /// <param name="response">Response.</param>
        /// <param name="length">Body length, or the length a HEAD response describes.</param>
        /// <param name="sendBody">False for HEAD responses.</param>
        internal static void SetBodyFraming(HttpListenerResponse response, long length, bool sendBody)
        {
            if (response.SendChunked && sendBody && length > 0) return;

            response.SendChunked = false;
            response.ContentLength64 = length;
        }

        /// <summary>
        /// Parse a single "bytes=start-end" or "bytes=start-" range.  Returns 0 when there is no Range header,
        /// 1 when a satisfiable range was parsed, and -1 when the range is malformed or unsatisfiable.
        /// </summary>
        /// <param name="header">Range header value, or null.</param>
        /// <param name="length">Object length.</param>
        /// <param name="start">First byte.</param>
        /// <param name="end">Last byte, inclusive.</param>
        /// <returns>0, 1, or -1.</returns>
        internal static int ParseRange(string? header, long length, out long start, out long end)
        {
            start = 0;
            end = 0;
            if (String.IsNullOrWhiteSpace(header)) return 0;
            if (!header.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return -1;

            string spec = header.Substring(6).Trim();
            int dash = spec.IndexOf('-');
            if (dash <= 0) return -1;

            if (!Int64.TryParse(spec.Substring(0, dash), out start)) return -1;
            string endText = spec.Substring(dash + 1);

            if (String.IsNullOrEmpty(endText)) end = length - 1;
            else if (!Int64.TryParse(endText, out end)) return -1;

            if (end > length - 1) end = length - 1;
            if (start < 0 || start >= length || end < start) return -1;
            return 1;
        }
    }
}
