![S3Lite icon](https://github.com/jchristn/S3Lite/raw/main/Assets/icon.ico)

# S3Lite

Lightweight Amazon S3 and S3-compatible storage client for .NET.

[![NuGet Version](https://img.shields.io/nuget/v/S3Lite.svg?style=flat)](https://www.nuget.org/packages/S3Lite/) [![NuGet](https://img.shields.io/nuget/dt/S3Lite.svg)](https://www.nuget.org/packages/S3Lite)

S3Lite keeps the surface area small while still covering the core bucket and object operations most applications actually need. It targets AWS S3, Less3, MinIO, LocalStack, and other S3-compatible endpoints without dragging in the official AWS SDK.

## Why S3Lite

- Small dependency footprint
- Simple fluent client configuration
- AWS S3 and S3-compatible endpoint support
- Anonymous access support for public buckets
- Caller-supplied `HttpClient` support for DI, proxying, custom handlers, and connection reuse
- Reverse-proxy / gateway routing that keeps the SigV4 signature bound to the upstream endpoint (useful for non-standard corporate reverse proxy configurations)
- Streaming uploads and downloads for large objects, without buffering the object in memory
- Built-in metrics and traces (BCL `Meter` / `ActivitySource` named `S3Lite`) for Prometheus, Tempo, Grafana, or any OTLP backend, with no exporter dependency
- Multi-targeted package: `netstandard2.0`, `netstandard2.1`, `net8.0`, and `net10.0`

## New in v1.6.0

- `Bucket.ListAsync` accepts a `delimiter`, so you can list one folder level at a time; the groups are returned in `ListBucketResult.CommonPrefixes`
- Upgrading: `delimiter` comes before `headers` and `token` in `ListAsync`, so pass those two by name. `ListBucketResult.Delimiter` is now null when the response has no delimiter
- See [CHANGELOG.md](CHANGELOG.md)

## New in v1.5.1

- Fix: responses sent with `Transfer-Encoding: chunked` (common with S3-compatible gateways and reverse proxies) are now read correctly. Previously every operation that reads a response body (listing buckets and objects, `GetAsync`, `GetStreamAsync`, multipart, delete-multiple, and error responses) failed with `InvalidOperationException: The REST response is configured with chunked transfer encoding`. Fixed by updating RestWrapper to 3.3.4 ([RestWrapper#15](https://github.com/jchristn/RestWrapper/issues/15))
- See [CHANGELOG.md](CHANGELOG.md)

## New in v1.5.0

- Added multipart uploads ([#1](https://github.com/jchristn/S3Lite/issues/1)) through `S3Client.Multipart`:
  - High-level `UploadAsync` (any stream), `UploadFileAsync`, and `UploadFromFactoryAsync`: upload objects up to 5 TiB, one part at a time by default, with opt-in parallel parts, progress reporting, and abort on failure
  - Low-level `CreateMultipartUploadAsync`, `UploadPartAsync`, `CompleteMultipartUploadAsync`, `AbortMultipartUploadAsync`, `ListPartsAsync`, and `ListMultipartUploadsAsync` for resumable or custom flows
- Multipart telemetry: a `S3 MultipartUpload` parent span, per-part spans, and part count and part size metrics
- Fixes: `Content-Type` is now sent on requests with an empty body (including zero-byte objects); caller header collections are copied per request instead of being modified; `versionId` and other query values are now URL-encoded
- The library now has nullable reference type annotations
- See [Multipart Uploads](#multipart-uploads) and [CHANGELOG.md](CHANGELOG.md)

## Installation

```bash
dotnet add package S3Lite
```

## Quick Start

### AWS S3 with Credentials

```csharp
using System;
using System.Text;
using S3Lite;
using S3Lite.ApiObjects;

S3Client s3 = new S3Client()
    .WithRegion("us-west-1")
    .WithAccessKey("AKIAIOSFODNN7EXAMPLE")
    .WithSecretKey("wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY")
    .WithRequestStyle(RequestStyleEnum.VirtualHostedStyle)
    .WithLogger(Console.WriteLine);

ListAllMyBucketsResult buckets = await s3.Service.ListBucketsAsync();

await s3.Object.WriteAsync(
    "my-bucket",
    "hello.txt",
    Encoding.UTF8.GetBytes("hello from s3lite"),
    "text/plain");

byte[] data = await s3.Object.GetAsync("my-bucket", "hello.txt");
Console.WriteLine(Encoding.UTF8.GetString(data));
```

### Anonymous Access for Public Buckets

If a bucket is public, simply omit credentials:

```csharp
using System;
using S3Lite;
using S3Lite.ApiObjects;

S3Client s3 = new S3Client()
    .WithRegion("us-west-1")
    .WithRequestStyle(RequestStyleEnum.VirtualHostedStyle);

ListBucketResult result = await s3.Bucket.ListAsync("public-dataset-bucket");
Console.WriteLine(result.Contents.Count);
```

### S3-Compatible Storage

```csharp
using S3Lite;

S3Client s3 = new S3Client()
    .WithHostname("localhost")
    .WithPort(9000)
    .WithProtocol(ProtocolEnum.Http)
    .WithRegion("us-west-1")
    .WithRequestStyle(RequestStyleEnum.PathStyle)
    .WithAccessKey("minioadmin")
    .WithSecretKey("minioadmin");
```

## Bring Your Own HttpClient

`S3Lite` now exposes the caller-supplied `HttpClient` support added in `RestWrapper` `v3.2.0`. Use this when you already manage `HttpClient` instances through dependency injection, need a custom handler pipeline, or want to centralize transport settings.

```csharp
using System;
using System.Net.Http;
using S3Lite;

HttpClient httpClient = new HttpClient();
httpClient.Timeout = TimeSpan.FromSeconds(30);

S3Client s3 = new S3Client(httpClient)
    .WithRegion("us-east-1")
    .WithHostname("s3.us-east-1.amazonaws.com")
    .WithRequestStyle(RequestStyleEnum.PathStyle)
    .WithAccessKey("AKIAIOSFODNN7EXAMPLE")
    .WithSecretKey("wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY");

bool exists = await s3.Bucket.ExistsAsync("my-bucket");
```

You can also attach one fluently:

```csharp
S3Client s3 = new S3Client()
    .WithHttpClient(httpClient)
    .WithRegion("us-east-1");
```

Notes:

- The caller owns the lifetime of the supplied `HttpClient`
- S3Lite does not dispose a caller-supplied `HttpClient`
- Transport behavior such as proxying, TLS, decompression, retries, and timeouts should be configured on your `HttpClient` or its handler

## Routing Through a Reverse Proxy / Gateway

Some environments require S3 traffic to egress through an intermediate host that forwards to the real endpoint. For example, `gateway.example.com` can be configured to act as a reverse proxy to `s3.us-west-1.amazonaws.com`.

SigV4 binds the signature to the request `Host`, so simply pointing the client at the gateway makes it sign for the gateway; once the gateway rewrites `Host` to the upstream endpoint, the signature no longer validates.

`GatewayConfig` solves this. When set, S3Lite modifies the HTTP request it is sending over the wire, while the SigV4 signature stays bound to the original destination configured via `WithHostname`. Attach it with `WithGateway`:

```csharp
using S3Lite;

S3Client s3 = new S3Client()
    .WithRegion("us-west-1")
    .WithHostname("s3.us-west-1.amazonaws.com")   // the real upstream endpoint the signature is bound to
    .WithPort(443)
    .WithProtocol(ProtocolEnum.Https)
    .WithRequestStyle(RequestStyleEnum.PathStyle)
    .WithAccessKey("AKIAIOSFODNN7EXAMPLE")
    .WithSecretKey("wJalrXUtnFEMI/K7MDENG/bPxRfiCYEXAMPLEKEY")
    .WithGateway(new GatewayConfig
    {
        Hostname = "gateway.example.com",         // gateway host only, no scheme or port
        Port = 8443,                              // omit (or 0) to reuse the client Port
        Protocol = ProtocolEnum.Https,            // omit (or null) to reuse the client Protocol
        BasePath = "/s3-proxy",                   // gateway base path prefix (skip if path does not need modification)
        PathRewrite = p => "/s3-proxy/" + p,      // gateway path rewrite (takes precedence over BasePath)
    });

byte[] content = await s3.Object.GetAsync("attachments-bucket", "cat-photo.jpg");
```

How it works:

- The connection (scheme, host, port) is created for `https://gateway.example.com`, so the gateway receives `Host=gateway.example.com`.
- The signature is computed for the **upstream request authority**, which is not necessarily `Hostname` verbatim. For `PathStyle` it is the endpoint (for example `s3.us-west-1.amazonaws.com`, including a non-standard port when configured); for `VirtualHostedStyle` it is bucket-prefixed (for example `my-bucket.s3.us-west-1.amazonaws.com`).
- The gateway is expected to undo all the modifications introduced by the `GatewayConfig`, which may include the host and path. The query parameters and body are expected to be passed through unmodified; if you happen to be in a situation where the gateway does want to perform such a rewrite, please let us know in an issue.

In other words, your app will send a TCP connection to `gateway.example.com` with a request like:

```
GET /s3-proxy/attachments-bucket/cat-photo.jpg HTTP/1.1
Host: gateway.example.com
Authorization: AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20260707/us-east-1/s3/aws4_request, SignedHeaders=host;x-amz-date, Signature=xxxxx
x-amz-date: 20260707T143000Z
User-Agent: S3Lite
```

As written, this request will not validate for `s3.us-west-1.amazonaws.com` -- it's the wrong domain name and path.
The gateway will then modify the request into a form like this before sending it upstream:

```
GET /attachments-bucket/cat-photo.jpg
Host: s3.us-west-1.amazonaws.com
Authorization: AWS4-HMAC-SHA256 Credential=AKIAIOSFODNN7EXAMPLE/20260707/us-east-1/s3/aws4_request, SignedHeaders=host;x-amz-date, Signature=xxxxx
x-amz-date: 20260707T143000Z
User-Agent: S3Lite
```

This time, the request will validate, because all the extras added by `GatewayConfig` were precisely undone by the gateway's behavior.
The gateway does not (and cannot) recompute the signature, so it stays unchanged from what the app authored; instead, we have constructed our request so that the signature isn't valid at the start but becomes valid after passing through the gateway.

`GatewayConfig.Hostname` must be the **gateway host only**. Supply the protocol via `GatewayConfig.Protocol` and the port via `GatewayConfig.Port` separately. When `Protocol` is null or `Port` is 0, the client's own `Protocol` / `Port` values are reused. Leave `Gateway` unset (or `Hostname` empty) to send requests directly to `Hostname`.

This is **not** a forward / HTTP (`CONNECT`) proxy. A forward proxy preserves the upstream `Host` end-to-end and needs no rewrite; to use one, leave `Gateway` unset and supply an `HttpClient` configured with a `WebProxy` via [`WithHttpClient`](#bring-your-own-httpclient) instead.

Thanks to `@danya02` for contributing this proxy/gateway support.

## Observability

S3Lite emits metrics and traces through the .NET base class library, a `Meter` and an `ActivitySource` both named `S3Lite`. It takes no dependency on any exporter and costs effectively nothing until a collector subscribes. Subscribe from your host:

```csharp
// Radiant
settings.Sources.AddMeter(S3LiteTelemetryNames.MeterName);
settings.Sources.AddActivitySource(S3LiteTelemetryNames.ActivitySourceName);

// or the OpenTelemetry SDK
builder.AddMeter("S3Lite");   // MeterProviderBuilder
builder.AddSource("S3Lite");  // TracerProviderBuilder
```

Each operation produces an `S3 <Operation>` client span (for example `S3 GetObject`) with `stage:sign`, `stage:send`, and `stage:response` children, and records `s3lite.client.operation.duration`, `s3lite.client.operations` (by `outcome` and `error.type`, such as `NoSuchKey` or `SlowDown`), per-stage latency, and in-flight counts. Object keys are kept off spans unless you opt in, and they never appear on metrics.

```csharp
client.WithTelemetry(new TelemetrySettings
{
    Enable = true,              // master switch (default true)
    PropagateContext = true,    // send W3C traceparent (default true)
    IncludeObjectKeys = false   // record aws.s3.key on spans (default false)
});
```

See [TELEMETRY.md](TELEMETRY.md) for the metrics and spans catalog, recommended alerts, and the Grafana dashboard at `Assets/grafana/s3lite-client.json`.

## Common Operations

### Service APIs

```csharp
ListAllMyBucketsResult buckets = await s3.Service.ListBucketsAsync();
```

### Bucket APIs

```csharp
bool exists = await s3.Bucket.ExistsAsync("my-bucket");

await s3.Bucket.WriteAsync("my-bucket", "us-west-1");

ListBucketResult objects = await s3.Bucket.ListAsync("my-bucket");

ListBucketResult filtered = await s3.Bucket.ListAsync("my-bucket", prefix: "images/");

ListBucketResult page = await s3.Bucket.ListAsync("my-bucket", continuationToken: "token-value", maxKeys: 100);

ListBucketResult delimited = await s3.Bucket.ListAsync("my-bucket", prefix: "photos/", delimiter: "/");
foreach (string folder in delimited.CommonPrefixes.Prefixes) Console.WriteLine(folder); // photos/2025/, photos/2026/

await s3.Bucket.DeleteAsync("my-bucket");
```

### Object APIs

```csharp
await s3.Object.WriteAsync("my-bucket", "notes/hello.txt", Encoding.UTF8.GetBytes("hello"));

bool exists = await s3.Object.ExistsAsync("my-bucket", "notes/hello.txt");

ObjectMetadata metadata = await s3.Object.GetMetadataAsync("my-bucket", "notes/hello.txt");

byte[] data = await s3.Object.GetAsync("my-bucket", "notes/hello.txt");

// Streaming variants for large objects (see Streaming Large Objects)
await s3.Object.WriteAsync("my-bucket", "notes/big.bin", sourceStream, sourceStream.Length);
using (S3ObjectStream stream = await s3.Object.GetStreamAsync("my-bucket", "notes/big.bin")) { /* read */ }
long copied = await s3.Object.GetToStreamAsync("my-bucket", "notes/big.bin", destinationStream);

await s3.Object.DeleteAsync("my-bucket", "notes/hello.txt");

// Batch delete (S3 delete-multiple). Returns per-object results; the call itself
// succeeds even when some objects fail - inspect result.Errors for failures.
DeleteResult result = await s3.Object.DeleteMultipleAsync(
    "my-bucket",
    new[] { "notes/hello.txt", "notes/world.txt" });

foreach (DeletedObject deleted in result.Deleted) Console.WriteLine("deleted " + deleted.Key);
foreach (DeleteError error in result.Errors) Console.WriteLine("failed " + error.Key + ": " + error.Code);

// Overload accepting explicit object/version identifiers, plus optional quiet mode.
DeleteResult quietResult = await s3.Object.DeleteMultipleAsync(
    "my-bucket",
    new[] { new ObjectIdentifier("notes/hello.txt"), new ObjectIdentifier("notes/world.txt", "versionId") },
    quiet: true);
```

## Streaming Large Objects

`Object.GetAsync` and the `byte[]` overload of `Object.WriteAsync` hold the whole object in memory, which is fine for small objects. For large objects, use the streaming APIs: data flows between the network and your stream in `StreamBufferSize` chunks (64 KB by default), so memory use stays flat regardless of object size.

### Upload from a Stream

```csharp
using (FileStream file = File.OpenRead("backup.tar.gz"))
{
    await s3.Object.WriteAsync("my-bucket", "backups/backup.tar.gz", file, file.Length, "application/gzip");
}
```

- Exactly `contentLength` bytes are read, starting at the stream's **current position**. The stream does not need to be seekable (network streams, pipes, and compression streams all work), and it may be longer than `contentLength`.
- S3Lite never closes or disposes your stream.
- If the stream ends before `contentLength` bytes are read, the upload fails with an `EndOfStreamException` (possibly wrapped in an `HttpRequestException`) and no object is created.
- Streamed uploads are signed with `UNSIGNED-PAYLOAD` (as the AWS SDKs do), so the stream is read only once. The request headers are still signed; use HTTPS to protect the payload in transit.
- S3 limits a single PUT to 5 GB.

### Download as a Stream

```csharp
using (S3ObjectStream stream = await s3.Object.GetStreamAsync("my-bucket", "videos/intro.mp4"))
{
    Console.WriteLine(stream.ContentLength + " bytes, " + stream.ContentType + ", ETag " + stream.ETag);
    await stream.CopyToAsync(responseBody);
}
```

`S3ObjectStream` is a read-only, forward-only `Stream` that reads directly from the HTTP response. It exposes `Bucket`, `Key`, `ContentLength`, `ContentType`, `ETag`, `LastModified`, `Headers`, and `BytesRead`. It holds an open connection, so **always dispose it**, even if you stop reading early.

### Download into a Stream

```csharp
using (FileStream file = File.Create("intro.mp4"))
{
    long bytes = await s3.Object.GetToStreamAsync("my-bucket", "videos/intro.mp4", file);
}
```

The destination is written from its current position and left open.

### Range Requests

All read APIs accept additional request headers, so you can fetch part of an object:

```csharp
NameValueCollection headers = new NameValueCollection();
headers.Add("Range", "bytes=0-1048575");

using (S3ObjectStream firstMegabyte = await s3.Object.GetStreamAsync("my-bucket", "videos/intro.mp4", headers: headers))
{
    // ...
}
```

## Multipart Uploads

Use `s3.Multipart` for large objects. A single PUT (`Object.WriteAsync`) is limited to 5 GiB and must be restarted from the beginning if it fails; a multipart upload sends the object in parts (up to 10,000 parts; AWS S3 allows objects up to 5 TiB) and only keeps one part's worth of data in flight at a time.

Objects at or below `MultipartThreshold` (16 MiB by default) are sent with a single PUT, so you can call the multipart APIs for every upload.

### Upload a Stream

```csharp
using (Stream source = GetSomeStream())
{
    UploadResult result = await s3.Multipart.UploadAsync("my-bucket", "backups/db.bak", source, knownLength, "application/octet-stream");
    Console.WriteLine(result.ETag + " in " + result.PartCount + " part(s)");
}
```

`UploadAsync` reads the stream once, from its current position, in order, so it works with non-seekable streams (network, pipe, compression). Parts are sent one at a time. S3Lite never closes your stream.

### Upload a File, with Parallel Parts

```csharp
MultipartUploadOptions options = new MultipartUploadOptions();
options.PartSize = 16 * 1024 * 1024;
options.MaxConcurrentParts = 4;
options.Progress = new Progress<MultipartUploadProgress>(p =>
    Console.WriteLine(p.BytesUploaded + " / " + p.TotalBytes + " bytes, " + p.PartsCompleted + " / " + p.TotalParts + " parts"));

UploadResult result = await s3.Multipart.UploadFileAsync("my-bucket", "videos/raw.mp4", "/data/raw.mp4", "video/mp4", options);
```

Parallel parts need an independent stream per part, so `MaxConcurrentParts` above 1 is accepted only by `UploadFileAsync` and `UploadFromFactoryAsync(bucket, key, Func<Stream> factory, contentLength, ...)`. The factory is called once per part and must return a new readable, seekable stream over the whole content; S3Lite seeks it to the part's offset and disposes it afterwards. Memory use is about `MaxConcurrentParts` × the buffer size, not the part size, because parts are streamed.

### Options

| Property | Default | Range | Description |
|---|---|---|---|
| `MultipartThreshold` | 16 MiB | 0 to 5 GiB | Objects at or below this size use a single PUT |
| `PartSize` | 8 MiB | 1 byte to 5 GiB | Requested part size; grown automatically (rounded up to 1 MiB) so the object fits in `MaximumPartCount` parts |
| `MinimumPartSize` | 5 MiB | 1 byte to 5 GiB | Smallest allowed `PartSize` (the S3 limit for all but the last part); lower it only for servers that allow smaller parts |
| `MaximumPartCount` | 10,000 | 1 to 10,000 | Maximum number of parts |
| `MaxConcurrentParts` | 1 | 1 to 64 | Parts in flight at once; above 1 only with a file or stream factory |
| `AbortOnFailure` | true | | Abort the upload when it fails or is canceled, so no incomplete parts are left stored |
| `AbortTimeout` | 30 s | 1 s to 10 min | Time allowed for that abort, which runs even after cancellation |
| `Progress` | null | | `IProgress<MultipartUploadProgress>` reported after each completed part |

### Failure Behavior

- S3Lite does not retry. The first failed part stops the upload (other in-flight parts are canceled), the upload is aborted when `AbortOnFailure` is true, and the original exception is rethrown.
- The exception's `Data["UploadId"]` holds the upload ID. If the abort also fails, `Data["AbortException"]` holds that error, and the incomplete upload may still be stored.
- `CompleteMultipartUploadAsync` checks the response body for an S3 `<Error>` document, which S3 may return with HTTP 200.
- Add a bucket lifecycle rule (`AbortIncompleteMultipartUpload`, for example after 7 days) so uploads abandoned by crashed processes do not keep accruing storage charges.

### Low-Level API

Use the low-level calls to resume an upload after a restart, to upload parts from different machines, or to control part boundaries yourself:

```csharp
string uploadId = await s3.Multipart.CreateMultipartUploadAsync("my-bucket", "big.bin", "application/octet-stream");
List<CompletedPart> parts = new List<CompletedPart>();

try
{
    parts.Add(await s3.Multipart.UploadPartAsync("my-bucket", "big.bin", uploadId, 1, firstStream, firstLength));
    parts.Add(await s3.Multipart.UploadPartAsync("my-bucket", "big.bin", uploadId, 2, secondStream, secondLength));
    await s3.Multipart.CompleteMultipartUploadAsync("my-bucket", "big.bin", uploadId, parts);
}
catch (Exception)
{
    await s3.Multipart.AbortMultipartUploadAsync("my-bucket", "big.bin", uploadId);
    throw;
}

// After a restart: find the upload and the parts already stored.
ListMultipartUploadsResult uploads = await s3.Multipart.ListMultipartUploadsAsync("my-bucket", prefix: "big.bin");
ListPartsResult stored = await s3.Multipart.ListPartsAsync("my-bucket", "big.bin", uploadId);
```

Every part except the last must be at least 5 MiB on AWS S3.

## Endpoint Guidance

The right hostname depends on the request style you choose:

| Request Style | Typical Hostname | Example URL |
|---|---|---|
| `VirtualHostedStyle` | `amazonaws.com` | `https://mybucket.s3.us-west-1.amazonaws.com/mykey` |
| `PathStyle` | `s3.us-west-1.amazonaws.com` | `https://s3.us-west-1.amazonaws.com/mybucket/mykey` |

For S3-compatible platforms such as Less3, MinIO, or LocalStack, point `Hostname` and `Port` at your service endpoint and usually prefer `PathStyle`.

## Key Client Properties

| Property | Description |
|---|---|
| `AccessKey` | Access key, or null for anonymous mode |
| `SecretKey` | Secret key, or null for anonymous mode |
| `HasCredentials` | True when both access key and secret key are configured |
| `Region` | Region used in request signing and URL construction |
| `Hostname` | Endpoint hostname |
| `Port` | Endpoint port |
| `Protocol` | `Http` or `Https` |
| `RequestStyle` | `VirtualHostedStyle` or `PathStyle` |
| `SignatureVersion` | Signature version used by the client |
| `HttpClient` | Optional caller-supplied `HttpClient` instance |
| `Gateway` | Optional `GatewayConfig` for reverse-proxy / gateway routing while signing for the upstream `Hostname` |
| `StreamBufferSize` | Buffer size in bytes for streaming uploads and downloads (default 65536) |
| `Logger` | Optional request logger callback |
| `Telemetry` | `TelemetrySettings` for metrics, traces, and context propagation (see [TELEMETRY.md](TELEMETRY.md)) |

## Error Behavior

S3Lite throws `WebException` for failed requests and includes useful context in the exception `Data` collection, including:

- `StatusCode`
- `URL`
- `RequestBody`
- `ResponseBody`
- S3 error metadata such as `RequestId`, `VersionId`, `Resource`, and `ErrorCode` when available

## Automated Testing

The repository uses Touchstone 1.x so the same shared descriptors can run through multiple hosts:

- `src/Test.Shared`: shared Touchstone descriptors and test configuration
- `src/Test.Automated`: console runner using `Touchstone.Cli`
- `src/Test.Xunit`: xUnit v2 adapter host (`Touchstone.Xunit2Adapter`)
- `src/Test.Nunit`: NUnit adapter host

The synthetic suites run against an in-process S3 server with no external dependencies. When credentials are configured, that server verifies every request's SigV4 signature and, for signed payloads, the body hash, the same way S3 does. The streaming suites also confirm that 64 MB transfers complete without buffering the object in memory.

The multipart suites run against the same synthetic server, which stores parts on disk, verifies signatures, and can inject failures (a failing part, an error document on Complete, a failing abort, slow parts) to test abort, cancellation, and concurrency.

The `Synthetic-Chunked-*` suites rerun the synthetic anonymous, authenticated, streaming, and multipart suites with the server sending every response body with `Transfer-Encoding: chunked` instead of `Content-Length`, the way many S3-compatible gateways and reverse proxies do. The `Synthetic-ChunkedResponses-*` suites also check that the server really sent chunked responses.

The live suites (`Connectivity`, `ObjectLifecycle`, and `MultipartLifecycle`) run when a bucket is configured.

### Validate Against MinIO and Less3 in Docker

With Docker running, one command starts each server in a throwaway container on a free `127.0.0.1` port, prepares it, runs every suite against it, and removes the container:

```bash
dotnet run --framework net10.0 --project src/Test.Automated -- --docker all --results results.json
```

- `--docker minio`, `--docker less3`, or `--docker all`. The command exits non-zero if Docker is not available; it never skips silently.
- MinIO uses `pgsty/minio:RELEASE.2026-08-04T00-00-00Z` by default (Docker Hub `minio/minio` and quay.io no longer publish images); override with `--minio-image <image>`. A bucket is created with `mc`.
- Less3 uses `jchristn77/less3:latest` by default; override with `--less3-image <image>`. Its generated `system.json` is copied out and `ValidateSignatures` is set to `true`, so signing is checked.
- `--results results.json` writes `results-minio.json` and `results-less3.json`.
- Containers and scratch files are removed when the run ends, fails, or is stopped with Ctrl+C.

v1.6.0 results (net8.0 and net10.0): Amazon S3 and MinIO passed all 500 cases; Less3 passed 499 of 500, with the same known defect described below.

v1.5.1 results (net10.0): MinIO passed all 486 cases; Less3 passed 485 of 486, with the same known defect described below.

v1.5.0 results (net8.0 and net10.0): MinIO passed all 281 cases. Less3 passed 280 of 281; the one failure is a known Less3 4.1.1 defect: after a GET of a zero-byte object, Less3 does not release the object's lock, so the later DELETE in `ObjectLifecycle` `CleanupObjects` returns 500. It reproduces with plain `curl --aws-sigv4` and with earlier S3Lite versions.

Behavior differences observed: MinIO's `ListMultipartUploads` only matches uploads whose key equals the `prefix` (AWS and Less3 also match shorter prefixes), so the live tests list by exact key.

The same steps by hand:

```bash
SCRATCH=$(mktemp -d)

# MinIO
docker run -d --rm --name s3lite-minio -p 127.0.0.1:19000:9000 \
  -e MINIO_ROOT_USER=s3liteadmin -e MINIO_ROOT_PASSWORD=s3litesecret123 \
  pgsty/minio:RELEASE.2026-08-04T00-00-00Z server /data
curl -s --retry 20 --retry-connrefused --retry-delay 1 http://127.0.0.1:19000/minio/health/live
docker exec s3lite-minio sh -c 'mc alias set local http://127.0.0.1:9000 s3liteadmin s3litesecret123 && mc mb local/s3lite-test'

# Less3, with signature validation enabled (its generated default is false)
mkdir -p $SCRATCH/less3/db $SCRATCH/less3/logs $SCRATCH/less3/temp $SCRATCH/less3/disk
docker run -d --name s3lite-less3-init jchristn77/less3:latest
sleep 5
docker cp s3lite-less3-init:/app/system.json $SCRATCH/less3/system.json && docker rm -f s3lite-less3-init
sed -i.bak 's/"ValidateSignatures": false/"ValidateSignatures": true/' $SCRATCH/less3/system.json
docker run -d --rm --name s3lite-less3 -p 127.0.0.1:18000:8000 \
  -v $SCRATCH/less3/system.json:/app/system.json -v $SCRATCH/less3/db:/app/db \
  -v $SCRATCH/less3/logs:/app/logs -v $SCRATCH/less3/temp:/app/temp -v $SCRATCH/less3/disk:/app/disk \
  jchristn77/less3:latest
curl -s --retry 20 --retry-all-errors --retry-delay 2 http://127.0.0.1:18000/healthz

# Run every suite against each server (repeat with --framework net8.0)
dotnet run --framework net10.0 --project src/Test.Automated -- -e 127.0.0.1 -p 19000 -r us-east-1 --http --path-style -a s3liteadmin -s s3litesecret123 -b s3lite-test
dotnet run --framework net10.0 --project src/Test.Automated -- -e 127.0.0.1 -p 18000 -r us-west-1 --http --path-style -a default -s default -b default

# Tear down
docker rm -f s3lite-minio s3lite-less3
rm -rf $SCRATCH
```

### Run the Console Runner

```bash
dotnet run --framework net8.0 --project src/Test.Automated -- -b my-bucket -a ACCESS_KEY -s SECRET_KEY
```

Optional arguments:

- `--endpoint <host>`
- `--port <port>`
- `--region <region>`
- `--http`
- `--https`
- `--path-style`
- `--virtual-hosted`
- `--verbose`
- `--skip-cleanup`
- `--skip-write-tests`
- `--results <path>`
- `--docker <minio|less3|all>`, `--minio-image <image>`, `--less3-image <image>`

### Run xUnit and NUnit

```bash
dotnet test src/Test.Xunit/Test.Xunit.csproj
dotnet test src/Test.Nunit/Test.Nunit.csproj
```

These runners read the same configuration from environment variables:

- `S3LITE_TEST_ENDPOINT`
- `S3LITE_TEST_PORT`
- `S3LITE_TEST_REGION`
- `S3LITE_TEST_ACCESS_KEY`
- `S3LITE_TEST_SECRET_KEY`
- `S3LITE_TEST_BUCKET`
- `S3LITE_TEST_PROTOCOL`
- `S3LITE_TEST_REQUEST_STYLE`
- `S3LITE_TEST_VERBOSE`
- `S3LITE_TEST_SKIP_CLEANUP`
- `S3LITE_TEST_SKIP_WRITE_TESTS`

## Example Projects

- `src/Test.S3`: interactive AWS S3 example
- `src/Test.S3Compatible`: interactive S3-compatible example
- `src/Test.Script`: script-style object hierarchy walkthrough
- `src/Test.LargeEnumeration`: large-listing exercise

## Feedback and Enhancements

Encounter an issue or have an enhancement request? Please open an issue or start a discussion in the repository.

## Version History

See [CHANGELOG.md](CHANGELOG.md) for release details.
