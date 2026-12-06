namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;
    using S3Lite.ApiObjects;

    /// <summary>
    /// Handles service-root requests (ListBuckets) for the synthetic server.  Thread safe.
    /// </summary>
    internal sealed class S3LiteSyntheticServiceHandler
    {
        private readonly S3LiteSyntheticStore _Store;
        private readonly S3LiteSyntheticResponder _Responder;

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="store">Store.</param>
        /// <param name="responder">Responder.</param>
        internal S3LiteSyntheticServiceHandler(S3LiteSyntheticStore store, S3LiteSyntheticResponder responder)
        {
            _Store = store ?? throw new ArgumentNullException(nameof(store));
            _Responder = responder ?? throw new ArgumentNullException(nameof(responder));
        }

        /// <summary>
        /// Handle a service-root request.
        /// </summary>
        /// <param name="request">Request.</param>
        /// <returns>Task.</returns>
        internal async Task HandleAsync(S3LiteSyntheticRequest request)
        {
            if (request.Method != "GET")
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.MethodNotAllowed, "/").ConfigureAwait(false);
                return;
            }

            if (!request.HasAuthorization)
            {
                await _Responder.SendErrorAsync(request.Response, ErrorCode.AccessDenied, "/").ConfigureAwait(false);
                return;
            }

            ListAllMyBucketsResult result = _Store.Read<ListAllMyBucketsResult>(buckets =>
            {
                List<Bucket> list = buckets.Values
                    .OrderBy(bucket => bucket.Name, StringComparer.Ordinal)
                    .Select(bucket => new Bucket(bucket.Name, bucket.CreatedUtc))
                    .ToList();
                return new ListAllMyBucketsResult(_Store.Owner, new Buckets(list));
            });

            await _Responder.SendXmlAsync(request.Response, 200, result, null).ConfigureAwait(false);
        }
    }
}
