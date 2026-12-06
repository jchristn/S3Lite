namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Security.Cryptography;
    using System.Threading;
    using System.Threading.Tasks;
    using AWSSignatureGenerator;

    /// <summary>
    /// Validates SigV4 signatures the way S3 does: the signature is recomputed from the received request and, for signed
    /// payloads, the body hash is checked against x-amz-content-sha256.  Thread safe.
    /// </summary>
    internal static class S3LiteSyntheticSignatureValidator
    {
        /// <summary>
        /// Validate a request.
        /// </summary>
        /// <param name="request">Request; its body is read and cached for signed payloads.</param>
        /// <param name="accessKey">Accepted access key.</param>
        /// <param name="secretKey">Secret key.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Null when valid; otherwise the failure reason, starting with "BadDigest" for a payload hash mismatch.</returns>
        internal static async Task<string?> ValidateAsync(S3LiteSyntheticRequest request, string accessKey, string secretKey, CancellationToken cancellationToken)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));

            NameValueCollection headers = request.Request.Headers;
            string authorization = headers["Authorization"] ?? String.Empty;
            if (!authorization.StartsWith("AWS4-HMAC-SHA256 ", StringComparison.Ordinal)) return "unsupported authorization scheme";

            string credential = ParseAuthorizationValue(authorization, "Credential=");
            string signedHeaderList = ParseAuthorizationValue(authorization, "SignedHeaders=");
            string providedSignature = ParseAuthorizationValue(authorization, "Signature=");

            string[] scope = credential.Split('/');
            if (scope.Length != 5) return "malformed credential scope";
            if (!String.Equals(scope[0], accessKey, StringComparison.Ordinal)) return "unknown access key";
            string region = scope[2];

            string? timestamp = headers["x-amz-date"];
            if (String.IsNullOrEmpty(timestamp)) return "missing x-amz-date";

            string? contentSha256 = headers["x-amz-content-sha256"];
            if (String.IsNullOrEmpty(contentSha256)) return "missing x-amz-content-sha256";

            bool unsigned = String.Equals(contentSha256, "UNSIGNED-PAYLOAD", StringComparison.Ordinal);
            byte[]? body = null;

            if (!unsigned)
            {
                body = await request.ReadBodyAsync(cancellationToken).ConfigureAwait(false);
                string actual = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
                if (!String.Equals(actual, contentSha256, StringComparison.Ordinal))
                    return "BadDigest: x-amz-content-sha256 " + contentSha256 + " does not match the body hash " + actual;
            }

            NameValueCollection signingHeaders = new NameValueCollection();
            List<string> signedHeaders = new List<string>();

            foreach (string name in signedHeaderList.Split(';'))
            {
                string trimmed = name.Trim();
                if (trimmed.Length < 1) continue;

                string? value = headers[trimmed];
                if (value == null) return "signed header '" + trimmed + "' was not received";

                signingHeaders[trimmed] = value;
                signedHeaders.Add(trimmed);
            }

            if (!signedHeaders.Contains("host")) return "host is not a signed header";

            string fullUrl = "http://" + headers["Host"] + request.Request.RawUrl;

            V4SignatureResult expected = new V4SignatureResult(
                timestamp,
                request.Request.HttpMethod.ToUpperInvariant(),
                fullUrl,
                accessKey,
                secretKey,
                region,
                "s3",
                signingHeaders,
                signedHeaders,
                unsigned ? null : body,
                unsigned ? V4PayloadHashEnum.Unsigned : V4PayloadHashEnum.Signed);

            if (!String.Equals(expected.Signature, providedSignature, StringComparison.Ordinal))
                return "signature mismatch for " + request.Request.HttpMethod + " " + request.Request.RawUrl;

            return null;
        }

        private static string ParseAuthorizationValue(string authorization, string fieldPrefix)
        {
            int start = authorization.IndexOf(fieldPrefix, StringComparison.Ordinal);
            if (start < 0) return String.Empty;
            start += fieldPrefix.Length;

            int end = authorization.IndexOf(',', start);
            if (end < 0) end = authorization.Length;

            return authorization.Substring(start, end - start).Trim();
        }
    }
}
