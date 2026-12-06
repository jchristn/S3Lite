namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using AWSSignatureGenerator;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteSyntheticConstants;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Creates synthetic servers and clients for the synthetic test suites.
    /// </summary>
    internal static class S3LiteSyntheticHarness
    {
        internal static S3Client CreateSyntheticClient(S3LiteSyntheticServer server, HttpClient? httpClient, bool authenticated)
        {
            if (server == null) throw new ArgumentNullException(nameof(server));

            S3Client client = httpClient == null ? new S3Client() : new S3Client(httpClient);

            client
                .WithHostname(server.Hostname)
                .WithPort(server.Port)
                .WithProtocol(ProtocolEnum.Http)
                .WithRegion(server.Region)
                .WithRequestStyle(RequestStyleEnum.PathStyle);

            if (authenticated)
            {
                client
                    .WithAccessKey(S3LiteSyntheticServer.AccessKey)
                    .WithSecretKey(S3LiteSyntheticServer.SecretKey);
            }

            return client;
        }

        internal static async Task ExecuteWithSyntheticClientAsync(
            RequestTransportMode mode,
            bool authenticated,
            Func<S3LiteSyntheticServer, HttpClient?, S3Client, CancellationToken, Task> executeAsync,
            CancellationToken cancellationToken)
        {
            await using S3LiteSyntheticServer server = await S3LiteSyntheticServer.StartAsync(cancellationToken).ConfigureAwait(false);
            SeedSyntheticServer(server);

            // Authenticated requests are verified the way S3 verifies them: the server recomputes the SigV4
            // signature from what it received and checks signed payload hashes against the body.
            server.ValidateSignatures = authenticated;

            HttpClient? httpClient = null;

            try
            {
                if (mode == RequestTransportMode.External)
                {
                    httpClient = server.CreateHttpClient();
                }

                S3Client client = CreateSyntheticClient(server, httpClient, authenticated);

                if (mode == RequestTransportMode.Internal)
                {
                    AssertNull(client.HttpClient, "internal-mode client HttpClient");
                }
                else
                {
                    AssertSame(httpClient!, client.HttpClient, "external-mode client HttpClient");
                }

                await executeAsync(server, httpClient, client, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                httpClient?.Dispose();
            }
        }

        internal static void SeedSyntheticServer(S3LiteSyntheticServer server)
        {
            if (server == null) throw new ArgumentNullException(nameof(server));

            server.SeedBucket(SyntheticBucketName, server.Region);
            server.SeedObject(SyntheticBucketName, SyntheticHelloKey, GetBytes(SyntheticHelloContent), "text/plain");
            server.SeedObject(SyntheticBucketName, SyntheticFolderKeyOne, GetBytes("one"), "text/plain");
            server.SeedObject(SyntheticBucketName, SyntheticFolderKeyTwo, GetBytes("two"), "text/plain");
            server.SeedObject(SyntheticBucketName, SyntheticOtherKey, GetBytes("three"), "text/plain");
        }
    }
}
