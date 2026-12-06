namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using RestWrapper;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteAssert;

    /// <summary>
    /// Guards suite: client defaults and public guard clauses.
    /// </summary>
    internal static class S3LiteGuardTests
    {
        internal static TestSuiteDescriptor BuildGuardSuite()
        {
            string suiteId = "Guards";

            return new TestSuiteDescriptor(
                suiteId,
                "Client defaults and public guard clauses",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "ClientDefaults", "S3Client exposes the expected defaults", ct => TestClientDefaultsAsync()),
                    new TestCaseDescriptor(suiteId, "ClientNullHttpClientConstructor", "S3Client rejects a null caller-supplied HttpClient", ct => TestClientNullHttpClientConstructorAsync()),
                    new TestCaseDescriptor(suiteId, "ClientPropertyGuards", "S3Client property guards reject invalid values", ct => TestClientPropertyGuardsAsync()),
                    new TestCaseDescriptor(suiteId, "ClientHttpClientRoundTrip", "S3Client can attach and clear a caller-supplied HttpClient", ct => TestClientHttpClientRoundTripAsync()),
                    new TestCaseDescriptor(suiteId, "ClientCredentialState", "S3Client credential state tracks configured keys", ct => TestClientCredentialStateAsync()),
                    new TestCaseDescriptor(suiteId, "ApiConstructorsRejectNull", "API helper constructors reject null S3Client instances", ct => TestApiConstructorsRejectNullAsync()),
                    new TestCaseDescriptor(suiteId, "BucketGuardClauses", "Bucket APIs reject invalid arguments before issuing requests", ct => TestBucketGuardClausesAsync()),
                    new TestCaseDescriptor(suiteId, "ObjectGuardClauses", "Object APIs reject invalid arguments before issuing requests", ct => TestObjectGuardClausesAsync()),
                    new TestCaseDescriptor(suiteId, "ObjectStreamGuardClauses", "Object stream APIs reject invalid arguments before issuing requests or reading the caller's stream", ct => TestObjectStreamGuardClausesAsync()),
                    new TestCaseDescriptor(suiteId, "ObjectDeleteMultipleGuardClauses", "Object.DeleteMultipleAsync rejects invalid arguments before issuing requests", ct => TestObjectDeleteMultipleGuardClausesAsync()),
                    new TestCaseDescriptor(suiteId, "ObjectIdentifierGuardClauses", "ObjectIdentifier rejects a null or empty key", ct => TestObjectIdentifierGuardClausesAsync()),
                    new TestCaseDescriptor(suiteId, "GatewayConfigPortGuard", "GatewayConfig.Port rejects out-of-range values and accepts boundaries", ct => TestGatewayConfigPortGuardAsync()),
                    new TestCaseDescriptor(suiteId, "GatewayRoundTrip", "S3Client can attach and clear a gateway configuration", ct => TestGatewayRoundTripAsync())
                });
        }

        internal static Task TestApiConstructorsRejectNullAsync()
        {
            AssertThrows<ArgumentNullException>(() => new BucketApis(null!));
            AssertThrows<ArgumentNullException>(() => new ObjectApis(null!));
            AssertThrows<ArgumentNullException>(() => new ServiceApis(null!));
            return Task.CompletedTask;
        }

        internal static Task TestGatewayConfigPortGuardAsync()
        {
            // Negative: ports outside the valid TCP range are rejected by the property setter.
            AssertThrows<ArgumentOutOfRangeException>(() => new GatewayConfig { Port = -1 });
            AssertThrows<ArgumentOutOfRangeException>(() => new GatewayConfig { Port = 65536 });

            // Positive: the boundary values are accepted and round-trip. Zero is the sentinel meaning
            // "inherit S3Client.Port", so it must remain a legal value.
            GatewayConfig low = new GatewayConfig { Port = 0 };
            GatewayConfig high = new GatewayConfig { Port = 65535 };

            AssertEqual(0, low.Port, "gateway inherit-sentinel port");
            AssertEqual(65535, high.Port, "gateway maximum port");

            return Task.CompletedTask;
        }

        internal static Task TestGatewayRoundTripAsync()
        {
            S3Client client = new S3Client();

            AssertNull(client.Gateway, "default gateway");

            GatewayConfig gateway = new GatewayConfig
            {
                Hostname = "s3.gateway.example.com",
                Port = 8443,
                Protocol = ProtocolEnum.Https
            };

            S3Client returned = client.WithGateway(gateway);

            AssertSame(client, returned, "WithGateway fluent return");
            AssertSame(gateway, client.Gateway, "configured gateway instance");

            client.WithGateway(null);
            AssertNull(client.Gateway, "cleared gateway");

            return Task.CompletedTask;
        }

        internal static async Task TestBucketGuardClausesAsync()
        {
            S3Client client = new S3Client();

            await AssertThrowsAsync<ArgumentNullException>(() => client.Bucket.ExistsAsync(null!)).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Bucket.ExistsAsync(String.Empty)).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Bucket.ListAsync(null!)).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentOutOfRangeException>(() => client.Bucket.ListAsync("bucket", maxKeys: 0)).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentOutOfRangeException>(() => client.Bucket.ListAsync("bucket", maxKeys: 1001)).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Bucket.WriteAsync(null!, "us-west-1")).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Bucket.WriteAsync("bucket", null!)).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Bucket.DeleteAsync(null!)).ConfigureAwait(false);
        }

        internal static Task TestClientCredentialStateAsync()
        {
            S3Client client = new S3Client();

            AssertFalse(client.HasCredentials, "S3Client should start without credentials.");

            client.WithAccessKey("access-key");
            AssertFalse(client.HasCredentials, "Supplying only an access key should not enable credentials.");

            client.WithSecretKey("secret-key");
            AssertTrue(client.HasCredentials, "Supplying both access and secret keys should enable credentials.");

            client.WithAccessKey(null);
            AssertFalse(client.HasCredentials, "Clearing the access key should disable credentials.");

            client.WithAccessKey("access-key");
            client.WithSecretKey(null);
            AssertFalse(client.HasCredentials, "Clearing the secret key should disable credentials.");

            return Task.CompletedTask;
        }

        internal static Task TestClientDefaultsAsync()
        {
            S3Client client = new S3Client();

            AssertEqual(65536, client.StreamBufferSize, "default stream buffer size");
            AssertEqual("amazonaws.com", client.Hostname, "default hostname");
            AssertEqual(443, client.Port, "default port");
            AssertEqual("us-west-1", client.Region, "default region");
            AssertEqual(ProtocolEnum.Https.ToString(), client.Protocol.ToString(), "default protocol");
            AssertEqual(RequestStyleEnum.VirtualHostedStyle.ToString(), client.RequestStyle.ToString(), "default request style");
            AssertEqual(SignatureVersionEnum.Version4.ToString(), client.SignatureVersion.ToString(), "default signature version");
            AssertFalse(client.HasCredentials, "S3Client should default to anonymous mode.");
            AssertNull(client.HttpClient, "default HttpClient");
            AssertNotNull(client.Service, "Service APIs");
            AssertNotNull(client.Bucket, "Bucket APIs");
            AssertNotNull(client.Object, "Object APIs");
            AssertNotNull(client.Serializer, "Serializer");
            AssertNotNull(client.Debug, "Debug settings");

            return Task.CompletedTask;
        }

        internal static Task TestClientHttpClientRoundTripAsync()
        {
            using HttpClient httpClient = new HttpClient();
            S3Client client = new S3Client(httpClient);

            AssertSame(httpClient, client.HttpClient, "constructor HttpClient");

            client.WithHttpClient(null);
            AssertNull(client.HttpClient, "cleared HttpClient");

            client.WithHttpClient(httpClient);
            AssertSame(httpClient, client.HttpClient, "reassigned HttpClient");

            return Task.CompletedTask;
        }

        internal static Task TestClientNullHttpClientConstructorAsync()
        {
            AssertThrows<ArgumentNullException>(() => new S3Client(null!));
            return Task.CompletedTask;
        }

        internal static Task TestClientPropertyGuardsAsync()
        {
            S3Client client = new S3Client();

            AssertThrows<ArgumentOutOfRangeException>(() => client.StreamBufferSize = 0);
            AssertThrows<ArgumentNullException>(() => client.Hostname = null!);
            AssertThrows<ArgumentOutOfRangeException>(() => client.Port = -1);
            AssertThrows<ArgumentOutOfRangeException>(() => client.Port = 65536);
            AssertThrows<ArgumentNullException>(() => client.Serializer = null!);
            AssertThrows<ArgumentNullException>(() => client.WithHostname(null!));

            return Task.CompletedTask;
        }

        internal static async Task TestObjectGuardClausesAsync()
        {
            S3Client client = new S3Client();

            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.ExistsAsync(null!, "key")).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.ExistsAsync("bucket", null!)).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetMetadataAsync(null!, "key")).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetMetadataAsync("bucket", null!)).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetAsync(null!, "key")).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetAsync("bucket", null!)).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.WriteAsync(null!, "key", Array.Empty<byte>())).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.WriteAsync("bucket", null!, Array.Empty<byte>())).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.DeleteAsync(null!, "key")).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.DeleteAsync("bucket", null!)).ConfigureAwait(false);
        }

        internal static async Task TestObjectDeleteMultipleGuardClausesAsync()
        {
            S3Client client = new S3Client();

            // Negative: null or empty bucket.
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.DeleteMultipleAsync(null!, new[] { "key" })).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.DeleteMultipleAsync(String.Empty, new[] { "key" })).ConfigureAwait(false);

            // Negative: null collections (both overloads).
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.DeleteMultipleAsync("bucket", (IEnumerable<string>)null!)).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentNullException>(() => client.Object.DeleteMultipleAsync("bucket", (IEnumerable<ObjectIdentifier>)null!)).ConfigureAwait(false);

            // Negative: empty collections (both overloads).
            await AssertThrowsAsync<ArgumentException>(() => client.Object.DeleteMultipleAsync("bucket", new List<string>())).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentException>(() => client.Object.DeleteMultipleAsync("bucket", new List<ObjectIdentifier>())).ConfigureAwait(false);

            // Negative: an entry with a null or empty key.
            await AssertThrowsAsync<ArgumentException>(() => client.Object.DeleteMultipleAsync("bucket", new[] { "good", String.Empty })).ConfigureAwait(false);
            await AssertThrowsAsync<ArgumentException>(() => client.Object.DeleteMultipleAsync("bucket", new List<ObjectIdentifier> { new ObjectIdentifier { Key = null } })).ConfigureAwait(false);

            // Negative: more than 1000 objects.
            List<string> tooMany = new List<string>();
            for (int i = 0; i < 1001; i++) tooMany.Add("key-" + i.ToString());
            await AssertThrowsAsync<ArgumentOutOfRangeException>(() => client.Object.DeleteMultipleAsync("bucket", tooMany)).ConfigureAwait(false);
        }

        internal static Task TestObjectIdentifierGuardClausesAsync()
        {
            // Negative: the convenience constructor rejects a null or empty key.
            AssertThrows<ArgumentNullException>(() => new ObjectIdentifier(null!));
            AssertThrows<ArgumentNullException>(() => new ObjectIdentifier(String.Empty));

            // Positive: a valid key round-trips, and a version id is optional.
            ObjectIdentifier withoutVersion = new ObjectIdentifier("my-key");
            AssertEqual("my-key", withoutVersion.Key, "object identifier key");
            AssertNull(withoutVersion.VersionId, "object identifier version id");

            ObjectIdentifier withVersion = new ObjectIdentifier("my-key", "v2");
            AssertEqual("v2", withVersion.VersionId, "object identifier explicit version id");

            return Task.CompletedTask;
        }

        internal static async Task TestObjectStreamGuardClausesAsync()
        {
            S3Client client = new S3Client();

            using (MemoryStream readable = new MemoryStream(new byte[4]))
            using (S3LiteHashingWriteStream unreadable = new S3LiteHashingWriteStream())
            using (MemoryStream unwritable = new MemoryStream(new byte[4], false))
            {
                // WriteAsync(Stream): null bucket/key/data, unreadable stream, negative length.
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.WriteAsync(null!, "key", readable, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.WriteAsync("bucket", null!, readable, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.WriteAsync("bucket", "key", (Stream)null!, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentException>(() => client.Object.WriteAsync("bucket", "key", unreadable, 4)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => client.Object.WriteAsync("bucket", "key", readable, -1)).ConfigureAwait(false);

                // GetStreamAsync: null bucket/key.
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetStreamAsync(null!, "key")).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetStreamAsync("bucket", null!)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetStreamAsync(String.Empty, "key")).ConfigureAwait(false);

                // GetToStreamAsync: null bucket/key/destination, unwritable destination.
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetToStreamAsync(null!, "key", readable)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetToStreamAsync("bucket", null!, readable)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentNullException>(() => client.Object.GetToStreamAsync("bucket", "key", null!)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentException>(() => client.Object.GetToStreamAsync("bucket", "key", unwritable)).ConfigureAwait(false);

                AssertEqual(0L, readable.Position, "Guard failures must not read from the caller's stream.");
            }
        }
    }
}
