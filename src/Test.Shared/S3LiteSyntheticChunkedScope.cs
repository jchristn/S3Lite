namespace Test.Shared
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Runs a test with every synthetic server it starts sending response bodies with HTTP 'Transfer-Encoding: chunked'
    /// instead of Content-Length, the way many S3-compatible gateways and reverse proxies do.
    /// The setting flows with the test's async context, so concurrently running tests are not affected.
    /// Thread safe.
    /// </summary>
    internal static class S3LiteSyntheticChunkedScope
    {
        private static readonly AsyncLocal<bool> _Enabled = new AsyncLocal<bool>();

        /// <summary>
        /// True when the current async context runs inside a chunked-response scope.
        /// </summary>
        internal static bool Enabled
        {
            get
            {
                return _Enabled.Value;
            }
        }

        /// <summary>
        /// Wrap a test body so it runs inside a chunked-response scope.
        /// </summary>
        /// <param name="chunked">False to return the body unchanged.</param>
        /// <param name="body">Test body.</param>
        /// <returns>Wrapped body.</returns>
        internal static Func<CancellationToken, Task> Wrap(bool chunked, Func<CancellationToken, Task> body)
        {
            if (body == null) throw new ArgumentNullException(nameof(body));
            if (!chunked) return body;

            return async ct =>
            {
                _Enabled.Value = true;
                await body(ct).ConfigureAwait(false);
            };
        }
    }
}
