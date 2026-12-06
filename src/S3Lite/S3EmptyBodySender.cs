namespace S3Lite
{
    using System;
    using System.Collections.Specialized;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;
    using RestWrapper;

    /// <summary>
    /// Sends a prepared, signed request whose body is empty but which must carry a Content-Type header, for example
    /// CreateMultipartUpload (where Content-Type sets the final object's content type) and empty-object writes.
    /// RestWrapper omits content, and therefore Content-Type, for an empty body, so these requests are sent with
    /// HttpClient directly and the response is wrapped in a RestResponse.
    /// Thread safe.
    /// </summary>
    internal static class S3EmptyBodySender
    {
        private static readonly Lazy<HttpClient> _SharedClient = new Lazy<HttpClient>(() => new HttpClient(), LazyThreadSafetyMode.ExecutionAndPublication);

        /// <summary>
        /// Send the request with an empty body and its Content-Type.
        /// </summary>
        /// <param name="req">Signed request.  Its URL, method, headers, authorization, and content type are used.</param>
        /// <param name="httpClient">Caller-supplied HttpClient, or null to use a shared internal client.</param>
        /// <param name="token">Cancellation token.</param>
        /// <returns>Response; the caller disposes it.</returns>
        internal static async Task<RestResponse> SendAsync(RestRequest req, HttpClient? httpClient, CancellationToken token)
        {
            if (req == null) throw new ArgumentNullException(nameof(req));

            HttpClient client = httpClient ?? _SharedClient.Value;

            using (HttpRequestMessage message = new HttpRequestMessage(req.Method, req.Url))
            {
                NameValueCollection headers = req.Headers ?? new NameValueCollection();
                foreach (string? key in headers.AllKeys)
                {
                    if (key == null) continue;
                    if (String.Equals(key, Constants.HeaderContentType, StringComparison.OrdinalIgnoreCase)) continue;
                    string[]? values = headers.GetValues(key);
                    if (values != null) message.Headers.TryAddWithoutValidation(key, values);
                }

                string? authorization = req.Authorization != null ? req.Authorization.Raw : null;
                if (!String.IsNullOrEmpty(authorization)) message.Headers.TryAddWithoutValidation("Authorization", authorization);

                ByteArrayContent content = new ByteArrayContent(Array.Empty<byte>());
                content.Headers.TryAddWithoutValidation(Constants.HeaderContentType, req.ContentType);
                message.Content = content;

                HttpResponseMessage response = await client.SendAsync(message, HttpCompletionOption.ResponseContentRead, token).ConfigureAwait(false);
                return new RestResponse(response);
            }
        }
    }
}
