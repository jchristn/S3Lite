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
    using System.Xml.Linq;
    using RestWrapper;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// InternalSurface suite: internal request-building, hashing, and stream helpers.
    /// </summary>
    internal static class S3LiteInternalSurfaceTests
    {
        internal static TestSuiteDescriptor BuildInternalSurfaceSuite()
        {
            string suiteId = "InternalSurface";

            return new TestSuiteDescriptor(
                suiteId,
                "Internal request-building and hashing behavior",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "BuildUrlVirtualHosted", "BuildUrl emits the default virtual-hosted URL", ct => TestBuildUrlVirtualHostedAsync()),
                    new TestCaseDescriptor(suiteId, "BuildUrlPathStyleVersionId", "BuildUrl emits path-style URLs with versionId", ct => TestBuildUrlPathStyleVersionIdAsync()),
                    new TestCaseDescriptor(suiteId, "BuildUrlServiceRoot", "BuildUrl emits the service root when no bucket is supplied", ct => TestBuildUrlServiceRootAsync()),
                    new TestCaseDescriptor(suiteId, "BuildRestRequestHeaders", "BuildRestRequest adds standard headers", ct => TestBuildRestRequestHeadersAsync()),
                    new TestCaseDescriptor(suiteId, "Sha256NullBytes", "Sha256(null) matches the documented empty payload hash", ct => TestSha256NullBytesAsync()),
                    new TestCaseDescriptor(suiteId, "Sha256StreamMatchesByteArray", "Sha256(Stream) matches Sha256(byte[])", ct => TestSha256StreamMatchesByteArrayAsync()),
                    new TestCaseDescriptor(suiteId, "WebExceptionBuilderParsesError", "WebExceptionBuilder copies S3 XML error metadata", ct => TestWebExceptionBuilderParsesErrorAsync()),
                    new TestCaseDescriptor(suiteId, "WebExceptionBuilderWithoutStatus", "WebExceptionBuilder throws when status code is unavailable", ct => TestWebExceptionBuilderWithoutStatusAsync()),
                    new TestCaseDescriptor(suiteId, "ListBucketCommonPrefixes", "Bucket listing XML preserves each common prefix", ct => TestListBucketCommonPrefixesAsync()),
                    new TestCaseDescriptor(suiteId, "ListBucketResultConstructors", "ListBucketResult constructor accepts omitted, null, and multiple common prefixes", ct => TestListBucketResultConstructorsAsync()),
                    new TestCaseDescriptor(suiteId, "ListBucketResultCommonPrefixesSetter", "ListBucketResult.CommonPrefixes can be replaced and cleared", ct => TestListBucketResultCommonPrefixesSetterAsync()),
                    new TestCaseDescriptor(suiteId, "ListBucketResultJson", "ListBucketResult JSON round-trips common prefixes once", ct => TestListBucketResultJsonAsync()),
                    new TestCaseDescriptor(suiteId, "ListBucketResultDelimiterXml", "ListBucketResult XML includes the delimiter only when set", ct => TestListBucketResultDelimiterXmlAsync()),
                    new TestCaseDescriptor(suiteId, "CombineGatewayPathNormalization", "CombineGatewayPath normalizes prefix and signed-path slashes", ct => TestCombineGatewayPathNormalizationAsync()),
                    new TestCaseDescriptor(suiteId, "BoundedReadStreamBehavior", "BoundedReadStream exposes exactly contentLength bytes from the current position and never closes the source", ct => TestBoundedReadStreamBehaviorAsync()),
                    new TestCaseDescriptor(suiteId, "BoundedReadStreamAsyncReads", "BoundedReadStream async and Memory reads honor the window and detect short sources", ct => TestBoundedReadStreamAsyncReadsAsync()),
                    new TestCaseDescriptor(suiteId, "TryParseLastModified", "TryParseLastModified parses the metadata header and tolerates missing or malformed values", ct => TestTryParseLastModifiedAsync()),
                    new TestCaseDescriptor(suiteId, "BuildRestResponseStreamGuards", "The streaming BuildRestResponse overload rejects a null stream and a negative length", ct => TestBuildRestResponseStreamGuardsAsync())
                });
        }

        internal static Task TestListBucketCommonPrefixesAsync()
        {
            SerializationHelper serializer = new SerializationHelper();
            string xml = "<ListBucketResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">"
                + "<CommonPrefixes><Prefix>folder/</Prefix></CommonPrefixes>"
                + "<CommonPrefixes><Prefix>other&amp;more/</Prefix></CommonPrefixes></ListBucketResult>";
            ListBucketResult result = serializer.DeserializeXml<ListBucketResult>(xml);
            AssertEqual(2, result.CommonPrefixes.Prefixes.Count, "deserialized common-prefix count");
            AssertEqual("folder/", result.CommonPrefixes.Prefixes[0], "first common prefix");
            AssertEqual("other&more/", result.CommonPrefixes.Prefixes[1], "second common prefix");

            result.CommonPrefixElements.Add(new CommonPrefixes(new List<string> { "third/" }));
            AssertEqual(3, result.CommonPrefixes.Prefixes.Count, "updated common-prefix count");
            AssertEqual("third/", result.CommonPrefixes.Prefixes[2], "updated common prefix");
            List<XElement> elements = XDocument.Parse(serializer.SerializeXml(result)).Root!.Elements("CommonPrefixes").ToList();
            AssertEqual(3, elements.Count, "serialized common-prefix count");
            AssertTrue(elements.All(element => element.Elements("Prefix").Count() == 1), "Each common-prefix element should have one prefix.");
            AssertEqual("other&more/", elements[1].Element("Prefix")!.Value, "serialized common prefix");

            ListBucketResult empty = serializer.DeserializeXml<ListBucketResult>("<ListBucketResult />");
            AssertEqual(0, empty.CommonPrefixes.Prefixes.Count, "absent common prefixes");
            AssertNull(empty.Delimiter, "absent delimiter");
            AssertEqual("/", serializer.DeserializeXml<ListBucketResult>("<ListBucketResult><Delimiter>/</Delimiter></ListBucketResult>").Delimiter, "response delimiter");
            return Task.CompletedTask;
        }

        internal static Task TestListBucketResultConstructorsAsync()
        {
            // These calls also guard source compatibility: a second constructor differing only in the
            // prefixes type makes the first two ambiguous and fails the build.
            List<ObjectMetadata> contents = new List<ObjectMetadata>();
            ListBucketResult omitted = new ListBucketResult("bucket", contents, 0, 1000);
            AssertEqual(0, omitted.CommonPrefixes.Prefixes.Count, "omitted common prefixes");
            AssertNull(omitted.Delimiter, "omitted delimiter");

            ListBucketResult explicitNull = new ListBucketResult("bucket", contents, 0, 1000, null, null, null, false, null, null, "us-west-1");
            AssertEqual(0, explicitNull.CommonPrefixes.Prefixes.Count, "null common prefixes");

            ListBucketResult multiple = new ListBucketResult("bucket", contents, 2, 1000, delimiter: "/", prefixes: new CommonPrefixes(new List<string> { "a/", "b/" }));
            AssertEqual(2, multiple.CommonPrefixes.Prefixes.Count, "constructed common prefixes");

            List<XElement> elements = XDocument.Parse(new SerializationHelper().SerializeXml(multiple)).Root!.Elements("CommonPrefixes").ToList();
            AssertEqual(2, elements.Count, "one XML element per constructed prefix");
            AssertTrue(elements.All(element => element.Elements("Prefix").Count() == 1), "Each common-prefix element should have one prefix.");
            return Task.CompletedTask;
        }

        internal static Task TestListBucketResultCommonPrefixesSetterAsync()
        {
            ListBucketResult result = new ListBucketResult();
            result.CommonPrefixes = new CommonPrefixes(new List<string> { "a/", "b/" });
            AssertEqual(2, result.CommonPrefixElements.Count, "assigned elements");
            AssertEqual("a/,b/", String.Join(",", result.CommonPrefixes.Prefixes), "assigned prefixes in order");

            result.CommonPrefixes = new CommonPrefixes(new List<string> { "c/" });
            AssertEqual("c/", String.Join(",", result.CommonPrefixes.Prefixes), "assignment replaces earlier prefixes");

            result.CommonPrefixes = null!;
            AssertEqual(0, result.CommonPrefixes.Prefixes.Count, "null clears prefixes");

            result.CommonPrefixElements = null!;
            AssertEqual(0, result.CommonPrefixes.Prefixes.Count, "null elements are treated as empty");
            return Task.CompletedTask;
        }

        internal static Task TestListBucketResultJsonAsync()
        {
            ListBucketResult result = new ListBucketResult();
            result.CommonPrefixes = new CommonPrefixes(new List<string> { "a/", "b/" });
            string json = System.Text.Json.JsonSerializer.Serialize(result);
            AssertTrue(!json.Contains("CommonPrefixElements"), "JSON should not repeat the prefixes as CommonPrefixElements.");
            ListBucketResult copy = System.Text.Json.JsonSerializer.Deserialize<ListBucketResult>(json)!;
            AssertEqual("a/,b/", String.Join(",", copy.CommonPrefixes.Prefixes), "JSON round-trip prefixes");
            return Task.CompletedTask;
        }

        internal static Task TestListBucketResultDelimiterXmlAsync()
        {
            SerializationHelper serializer = new SerializationHelper();
            AssertEqual(0, XDocument.Parse(serializer.SerializeXml(new ListBucketResult())).Root!.Elements("Delimiter").Count(), "unset delimiter elements");
            AssertEqual("|", XDocument.Parse(serializer.SerializeXml(new ListBucketResult { Delimiter = "|" })).Root!.Element("Delimiter")!.Value, "set delimiter");
            return Task.CompletedTask;
        }

        internal static Task TestCombineGatewayPathNormalizationAsync()
        {
            // A prefix supplied with or without leading/trailing slashes yields the same combined path.
            AssertEqual("/s3/bucket/key", S3UrlBuilder.CombineGatewayPath("s3", "/bucket/key"), "prefix without leading slash");
            AssertEqual("/s3/bucket/key", S3UrlBuilder.CombineGatewayPath("/s3", "/bucket/key"), "prefix with leading slash");
            AssertEqual("/s3/bucket/key", S3UrlBuilder.CombineGatewayPath("/s3/", "/bucket/key"), "prefix with trailing slash");

            // A signed path missing its leading slash is normalized to an absolute path.
            AssertEqual("/s3/bucket/key", S3UrlBuilder.CombineGatewayPath("/s3", "bucket/key"), "signed path without leading slash");

            // An empty signed path collapses to the prefix root.
            AssertEqual("/s3/", S3UrlBuilder.CombineGatewayPath("/s3", String.Empty), "empty signed path");

            // A multi-segment prefix is preserved intact.
            AssertEqual("/proxy/s3/bucket/key", S3UrlBuilder.CombineGatewayPath("/proxy/s3/", "/bucket/key"), "multi-segment prefix");

            return Task.CompletedTask;
        }

        internal static Task TestBuildRestRequestHeadersAsync()
        {
            S3Client client = new S3Client();

            using (RestRequest request = client.Executor.BuildRestRequest(HttpMethod.Put, "http://127.0.0.1:9000/test", "text/plain"))
            {
                AssertEqual(HttpMethod.Put.ToString(), request.Method.ToString(), "request method");
                AssertEqual(Constants.HeaderUserAgentValue, request.Headers[Constants.HeaderUserAgent], "user agent header");
                AssertEqual("text/plain", request.Headers[Constants.HeaderContentType], "content type header");
            }

            return Task.CompletedTask;
        }

        internal static Task TestBuildUrlPathStyleVersionIdAsync()
        {
            S3Client client = new S3Client();
            client.RequestStyle = RequestStyleEnum.PathStyle;
            client.Protocol = ProtocolEnum.Http;
            client.Hostname = "127.0.0.1";
            client.Port = 9000;
            client.Region = String.Empty;

            string url = client.Urls.Build("demo-bucket", "folder/file.txt", "v1");

            AssertEqual("http://127.0.0.1:9000/demo-bucket/folder/file.txt?versionId=v1", url, "path-style URL");
            return Task.CompletedTask;
        }

        internal static Task TestBuildUrlServiceRootAsync()
        {
            S3Client client = new S3Client();
            string url = client.Urls.Build();

            AssertEqual("https://s3.us-west-1.amazonaws.com:443/", url, "service root URL");
            return Task.CompletedTask;
        }

        internal static Task TestBuildUrlVirtualHostedAsync()
        {
            S3Client client = new S3Client();
            string url = client.Urls.Build("demo-bucket", "hello.txt");

            AssertEqual("https://demo-bucket.s3.us-west-1.amazonaws.com:443/hello.txt", url, "virtual-hosted URL");
            return Task.CompletedTask;
        }

        internal static Task TestSha256NullBytesAsync()
        {
            S3Client client = new S3Client();
            byte[] hash = S3Hashing.Sha256((byte[]?)null!);

            AssertByteArraysEqual(BytesFromHexString(Constants.EmptySha256Hash), hash, "empty SHA256");
            return Task.CompletedTask;
        }

        internal static Task TestSha256StreamMatchesByteArrayAsync()
        {
            S3Client client = new S3Client();
            byte[] data = System.Text.Encoding.UTF8.GetBytes("hash me");
            byte[] byteHash = S3Hashing.Sha256(data);

            using (MemoryStream stream = new MemoryStream(data))
            {
                byte[] streamHash = S3Hashing.Sha256(stream);
                AssertByteArraysEqual(byteHash, streamHash, "stream SHA256");
            }

            return Task.CompletedTask;
        }

        internal static Task TestWebExceptionBuilderParsesErrorAsync()
        {
            S3Client client = new S3Client();
            Error error = new Error(ErrorCode.NoSuchKey, "missing.txt", "v1", "req-123", "/demo-bucket/missing.txt");
            string xml = client.Serializer.SerializeXml(error);
            WebException exception = client.Errors.Build(404, "http://localhost/demo-bucket/missing.txt", null, xml);

            AssertEqual("The specified key does not exist.", exception.Message, "web exception message");
            AssertWebException(exception, 404, ErrorCode.NoSuchKey.ToString(), "missing.txt");
            AssertEqual("v1", exception.Data["VersionId"]?.ToString(), "web exception version id");
            AssertEqual("req-123", exception.Data["RequestId"]?.ToString(), "web exception request id");
            AssertEqual("/demo-bucket/missing.txt", exception.Data["Resource"]?.ToString(), "web exception resource");

            return Task.CompletedTask;
        }

        internal static Task TestWebExceptionBuilderWithoutStatusAsync()
        {
            S3Client client = new S3Client();

            AssertThrows<WebException>(
                () => client.Errors.Build(null, "http://localhost/demo-bucket/missing.txt", null, null),
                exception =>
                {
                    AssertEqual(
                        "Unable to connect to the specified URL: http://localhost/demo-bucket/missing.txt.",
                        exception.Message,
                        "statusless web exception message");
                });

            return Task.CompletedTask;
        }

        internal static Task TestBoundedReadStreamBehaviorAsync()
        {
            byte[] data = S3LitePatternStream.ToArray(100);

            // Constructor guards.
            AssertThrows<ArgumentNullException>(() => new BoundedReadStream(null!, 1));
            AssertThrows<ArgumentOutOfRangeException>(() => new BoundedReadStream(new MemoryStream(data), -1));
            AssertThrows<ArgumentException>(() => new BoundedReadStream(new S3LiteHashingWriteStream(), 1));

            // Seekable source: exposes exactly the requested window from the current position.
            using (MemoryStream inner = new MemoryStream(data))
            {
                inner.Position = 40;

                using (BoundedReadStream bounded = new BoundedReadStream(inner, 25))
                {
                    AssertTrue(bounded.CanRead, "CanRead");
                    AssertTrue(bounded.CanSeek, "CanSeek is reported so the HTTP layer can compute Content-Length");
                    AssertFalse(bounded.CanWrite, "CanWrite");
                    AssertEqual(25L, bounded.Length, "Length");
                    AssertEqual(0L, bounded.Position, "initial Position");

                    // Setting the current position is a no-op (the HTTP layer resets to 0 before sending).
                    bounded.Position = 0;

                    byte[] buffer = new byte[100];
                    int first = bounded.Read(buffer, 0, 10);
                    int second = bounded.Read(buffer, 10, 100 - 10);
                    AssertEqual(10, first, "first read");
                    AssertEqual(15, second, "second read is capped at the window");
                    AssertEqual(0, bounded.Read(buffer, 0, 10), "read at the end of the window");
                    AssertEqual(65L, inner.Position, "underlying stream is not read past the window");

                    byte[] expected = new byte[25];
                    Array.Copy(data, 40, expected, 0, 25);
                    AssertByteArraysEqual(expected, buffer.Take(25).ToArray(), "window content");

                    // A seekable source can be rewound within the window (HTTP retries).
                    bounded.Position = 5;
                    AssertEqual(45L, inner.Position, "underlying position after rewind");
                    AssertEqual(20L, bounded.Seek(15, SeekOrigin.Current), "Seek from current");
                    AssertEqual(25L, bounded.Seek(0, SeekOrigin.End), "Seek from end");
                    AssertThrows<ArgumentOutOfRangeException>(() => bounded.Position = 26);
                    AssertThrows<ArgumentOutOfRangeException>(() => bounded.Seek(-1, SeekOrigin.Begin));

                    AssertThrows<NotSupportedException>(() => bounded.Write(buffer, 0, 1));
                    AssertThrows<NotSupportedException>(() => bounded.SetLength(1));
                    bounded.Flush();

                    AssertThrows<ArgumentNullException>(() => ReadInto(bounded, null!, 0, 1));
                    AssertThrows<ArgumentOutOfRangeException>(() => ReadInto(bounded, buffer, -1, 1));
                    AssertThrows<ArgumentOutOfRangeException>(() => ReadInto(bounded, buffer, 0, -1));
                    AssertThrows<ArgumentException>(() => ReadInto(bounded, buffer, 95, 10));
                }

                // Disposing the window leaves the caller's stream open.
                AssertTrue(inner.CanRead, "underlying stream remains open");
            }

            // Non-seekable source: cannot be repositioned, and a short source raises EndOfStreamException.
            using (S3LiteNonSeekableStream inner = new S3LiteNonSeekableStream(new MemoryStream(data, 0, 10)))
            using (BoundedReadStream bounded = new BoundedReadStream(inner, 20))
            {
                byte[] buffer = new byte[64];
                AssertEqual(10, bounded.Read(buffer, 0, 64), "available bytes");
                AssertThrows<NotSupportedException>(() => bounded.Position = 0);
                AssertThrows<EndOfStreamException>(() => ReadInto(bounded, buffer, 0, 64));
            }

            // Zero-length window never touches the source.
            using (MemoryStream inner = new MemoryStream(data))
            using (BoundedReadStream bounded = new BoundedReadStream(inner, 0))
            {
                AssertEqual(0, bounded.Read(new byte[8], 0, 8), "zero-length read");
                AssertEqual(0L, inner.Position, "source untouched");
            }

            // Disposed window rejects reads.
            BoundedReadStream disposed = new BoundedReadStream(new MemoryStream(data), 10);
            disposed.Dispose();
            AssertFalse(disposed.CanRead, "CanRead after disposal");
            AssertThrows<ObjectDisposedException>(() => ReadInto(disposed, new byte[1], 0, 1));

            return Task.CompletedTask;
        }

        internal static async Task TestBoundedReadStreamAsyncReadsAsync()
        {
            byte[] data = S3LitePatternStream.ToArray(50);

            using (MemoryStream inner = new MemoryStream(data))
            using (BoundedReadStream bounded = new BoundedReadStream(inner, 30))
            {
                byte[] buffer = new byte[64];
                int first = await bounded.ReadAsync(buffer, 0, 20, CancellationToken.None).ConfigureAwait(false);
                int second = await bounded.ReadAsync(buffer.AsMemory(20, 44), CancellationToken.None).ConfigureAwait(false);
                int third = await bounded.ReadAsync(buffer, 0, 10, CancellationToken.None).ConfigureAwait(false);

                AssertEqual(20, first, "first async read");
                AssertEqual(10, second, "memory read capped at the window");
                AssertEqual(0, third, "async read at the end of the window");
                AssertByteArraysEqual(data.Take(30).ToArray(), buffer.Take(30).ToArray(), "async window content");
            }

            using (S3LiteNonSeekableStream inner = new S3LiteNonSeekableStream(new MemoryStream(data, 0, 5)))
            using (BoundedReadStream bounded = new BoundedReadStream(inner, 6))
            {
                byte[] buffer = new byte[8];
                AssertEqual(5, await bounded.ReadAsync(buffer, 0, 8, CancellationToken.None).ConfigureAwait(false), "available bytes");
                await AssertThrowsAsync<EndOfStreamException>(() => bounded.ReadAsync(buffer, 0, 8, CancellationToken.None)).ConfigureAwait(false);
                await AssertThrowsAsync<EndOfStreamException>(async () => await bounded.ReadAsync(buffer.AsMemory(), CancellationToken.None).ConfigureAwait(false)).ConfigureAwait(false);
            }
        }

        internal static Task TestTryParseLastModifiedAsync()
        {
            DateTime parsed;

            AssertFalse(Helpers.TryParseLastModified(null!, out parsed), "null headers");
            AssertFalse(Helpers.TryParseLastModified(new NameValueCollection(), out parsed), "missing header");

            NameValueCollection malformed = new NameValueCollection();
            malformed.Add("x-amz-meta-s3b-last-modified", "not a date");
            AssertFalse(Helpers.TryParseLastModified(malformed, out parsed), "malformed header does not throw");

            DateTime expected = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            NameValueCollection valid = new NameValueCollection(StringComparer.InvariantCultureIgnoreCase);
            valid.Add("X-Amz-Meta-S3b-Last-Modified", expected.ToString("o"));
            AssertTrue(Helpers.TryParseLastModified(valid, out parsed), "valid header");
            AssertEqual(expected.ToString("o"), parsed.ToUniversalTime().ToString("o"), "parsed timestamp");

            return Task.CompletedTask;
        }

        internal static async Task TestBuildRestResponseStreamGuardsAsync()
        {
            S3Client client = new S3Client();

            using (RestWrapper.RestRequest request = client.Executor.BuildRestRequest(HttpMethod.Put, "http://127.0.0.1:9/bucket/key"))
            {
                await AssertThrowsAsync<ArgumentNullException>(() => client.Executor.BuildRestResponse(request, (Stream)null!, 1)).ConfigureAwait(false);
                await AssertThrowsAsync<ArgumentOutOfRangeException>(() => client.Executor.BuildRestResponse(request, new MemoryStream(), -1)).ConfigureAwait(false);
            }

            AssertEqual("UNSIGNED-PAYLOAD", Constants.UnsignedPayload, "unsigned payload literal");
        }
    }
}
