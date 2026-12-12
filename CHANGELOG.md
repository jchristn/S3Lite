# Changelog

## v1.6.0 - 2026-12-11

Delimiter support for bucket listings ([#7](https://github.com/jchristn/S3Lite/pull/7), thanks to [Devin Lyons](https://github.com/devinlyons)).

- `Bucket.ListAsync` accepts a `delimiter`, which groups keys into common prefixes (for example, `delimiter: "/"` lists one folder level)
- Fix: `ListBucketResult.CommonPrefixes` returns every common prefix. S3 sends one `<CommonPrefixes>` element per prefix, and only the first was kept
- Added `ListBucketResult.CommonPrefixElements`, the XML form with one element per prefix. It is not included in JSON
- Behavior changes to check when upgrading:
  - In `Bucket.ListAsync`, `delimiter` comes before `headers` and `token`. Callers that pass either of those by position need to use named arguments, and assemblies compiled against an earlier version must be recompiled
  - `ListBucketResult.Delimiter` is null when the response has no delimiter; it previously reported `/`. Serialized XML omits the element when it is unset
  - `ListBucketResult.CommonPrefixes` returns a new object on each read, so adding to the returned list has no effect. Assign the property instead
- Dependency update: System.Text.Json 10.0.16 on `netstandard2.0`, `netstandard2.1`, and `net8.0`, for [GHSA-jhxf-6qff-p2jg](https://github.com/advisories/GHSA-jhxf-6qff-p2jg) and [GHSA-mr7c-36pq-2g89](https://github.com/advisories/GHSA-mr7c-36pq-2g89)
- Tests: 486 -> 500 cases, covering delimited listings (synthetic, paged, and live), common prefix XML and JSON, and `ListBucketResult` construction

## v1.5.1 - 2026-12-07

Fixes reading responses sent with `Transfer-Encoding: chunked`. No API changes.

- Fix: S3-compatible endpoints that return response bodies with `Transfer-Encoding: chunked` instead of `Content-Length` (for example `s3.cstcloud.cn`, and many endpoints behind nginx or other reverse proxies) now work. Previously every operation that reads a response body failed with `InvalidOperationException: The REST response is configured with chunked transfer encoding.  Use ReadChunkAsync() instead.`: `Service.ListBucketsAsync`, `Bucket.ListAsync`, `Object.GetAsync`, `GetStreamAsync`, `GetToStreamAsync`, `DeleteMultipleAsync`, the multipart calls, and error responses, which surfaced that exception instead of the S3 error code. Reported in [RestWrapper#15](https://github.com/jchristn/RestWrapper/issues/15)
- Dependency update: RestWrapper 3.3.3 -> 3.3.4, which contains the fix
- Tests:
  - The synthetic server can send every response body with `Transfer-Encoding: chunked` (HEAD and empty responses keep `Content-Length`)
  - New `Synthetic-Chunked-{Anonymous,Authenticated,Streaming,Multipart}-{Internal,External}` suites rerun those synthetic suites with chunked responses
  - New `Synthetic-ChunkedResponses-{Internal,External}` suites cover listing, object and streaming downloads, error documents, delete-multiple, and multipart with chunked responses, and check that the server really sent them chunked
  - Fix `AssertThrows`/`AssertThrowsAsync`, which passed without an exception when the expected type was `InvalidOperationException`
  - Streaming download tests accept the documented unknown-length behavior for chunked responses (`S3ObjectStream.ContentLength` is null and `Length` throws `NotSupportedException`)
  - 281 -> 486 test cases; validated against MinIO (all pass) and Less3 (all pass except the known Less3 zero-byte object lock defect)

## v1.5.0 - 2026-12-06

Multipart uploads ([#1](https://github.com/jchristn/S3Lite/issues/1)). Backward compatible apart from the behavior fixes listed below.

- Added `S3Client.Multipart` (`MultipartApis`):
  - `UploadAsync(bucket, key, Stream, contentLength, ...)`: uploads from any readable stream, including non-seekable ones, one part at a time
  - `UploadFileAsync(bucket, key, filePath, ...)` and `UploadFromFactoryAsync(bucket, key, Func<Stream>, contentLength, ...)`: also support parallel parts through `MaxConcurrentParts`
  - Objects at or below `MultipartThreshold` (16 MiB) are sent with one PUT; larger ones are split into parts, with the part size grown automatically to stay within 10,000 parts
  - On failure or cancellation, in-flight parts are canceled and the upload is aborted (`AbortOnFailure`, `AbortTimeout`); the original exception is rethrown with `Data["UploadId"]`, plus `Data["AbortException"]` if the abort failed. No retries
  - Progress through `IProgress<MultipartUploadProgress>`; results through `UploadResult`
  - Low-level calls: `CreateMultipartUploadAsync`, `UploadPartAsync`, `CompleteMultipartUploadAsync` (detects an `<Error>` document returned with HTTP 200), `AbortMultipartUploadAsync`, `ListPartsAsync`, `ListMultipartUploadsAsync`
  - New types: `MultipartUploadOptions`, `MultipartUploadProgress`, `UploadResult`, and `ApiObjects` `CompletedPart`, `CompleteMultipartUpload`, `CompleteMultipartUploadResult`, `InitiateMultipartUploadResult`, `ListPartsResult`, `Part`, `ListMultipartUploadsResult`, `MultipartUpload`
- Telemetry: operations `CreateMultipartUpload`, `UploadPart`, `CompleteMultipartUpload`, `AbortMultipartUpload`, `ListParts`, `ListMultipartUploads`, and the `S3 MultipartUpload` parent span; metrics `s3lite.client.multipart.parts` and `s3lite.client.multipart.part.size`; span attributes `aws.s3.upload_id`, `aws.s3.part_number`, and `s3lite.multipart.*`. The Grafana dashboard has a new Multipart Uploads row, and TELEMETRY.md has a new alert example
- Fixes:
  - Requests with an empty body now send their `Content-Type`; previously it was dropped, so zero-byte objects lost their content type
  - Caller-supplied header collections are copied for each request instead of being modified (S3Lite previously added `x-amz-date` and `x-amz-content-sha256` to them, which broke signing when one collection was reused)
  - `versionId` and other query values are now URL-encoded
  - `WithPort` now validates the port like the `Port` property
- Changes:
  - The library now has nullable reference type annotations
  - `SerializationHelper.DeserializeXml` now throws `InvalidOperationException` instead of returning null when the document deserializes to nothing
  - XML documentation now covers exceptions, defaults and ranges, and thread safety; `src/S3Lite/S3Lite.xml` is no longer tracked (the package still includes the XML docs for every target framework)
  - Code style pass: usings inside namespaces, one class per file, the request pipeline extracted from `S3Client`
- Tests:
  - Synthetic server: handles requests concurrently, stores multipart parts on disk, and can inject failures (failing part, error on Complete, failing abort, slow parts)
  - New suites `Multipart-Guards`, `Multipart-Internal`, `Synthetic-Multipart-{Internal,External}`, `Synthetic-Multipart-Large-{Internal,External}` (64 MiB uploads checked for flat memory use), and the live `MultipartLifecycle` suite
  - New `Test.Automated --docker <minio|less3|all>` runs every suite against MinIO and Less3 in throwaway containers (see README)
  - 213 -> 281 test cases; validated against MinIO (all pass) and Less3 (all pass except the known Less3 zero-byte object lock defect)

## v1.4.0 - 2026-12-06

Streaming support for large objects ([#1](https://github.com/jchristn/S3Lite/issues/1)). Backward compatible: every existing API keeps its signature and behavior.

- Added `Object.WriteAsync(string bucket, string key, Stream data, long contentLength, ...)`: uploads exactly `contentLength` bytes from the stream's current position without buffering. Works with non-seekable streams, always sends `Content-Length` (never chunked transfer encoding), never closes the caller's stream, and fails with `EndOfStreamException` if the stream ends early. Signed with `UNSIGNED-PAYLOAD` so the stream is read only once
- Added `Object.GetStreamAsync(...)` returning `S3ObjectStream`, a read-only, forward-only stream over the response body with `Bucket`, `Key`, `ContentLength`, `ContentType`, `ETag`, `LastModified`, `Headers`, and `BytesRead`. Disposing it releases the connection and completes the operation's telemetry
- Added `Object.GetToStreamAsync(..., Stream destination, ...)`: copies an object into a caller-supplied stream and returns the number of bytes written
- `S3Client.StreamBufferSize` (previously unused) now sets the buffer size for streaming uploads and downloads
- `Object.GetMetadataAsync` no longer throws when the `x-amz-meta-s3b-last-modified` header is malformed
- Telemetry: streamed operations report as `PutObject` / `GetObject`; for `GetStreamAsync` the operation and its `stage:response` span stay open until the stream is disposed (see TELEMETRY.md)
- Replaced the remaining `var` declarations with explicit types
- Dependencies: `AWSSignatureGenerator` `1.1.0` -> `1.1.2`, `RestWrapper` `3.3.1` -> `3.3.3`, `PrettyId` `2.0.1` -> `2.0.3`, `System.Diagnostics.DiagnosticSource` (netstandard targets) `10.0.12` -> `11.0.0`
- Tests:
  - Migrated to Touchstone 1.x: `Touchstone.Core` / `Touchstone.Cli` / `Touchstone.NunitAdapter` `0.2.0` -> `1.1.0`, and `Touchstone.XunitAdapter` `0.2.0` -> `Touchstone.Xunit2Adapter` `1.1.0` (suite IDs now use `-` instead of `.`, for example `Synthetic-Authenticated-Internal`)
  - Updated `Microsoft.NET.Test.Sdk` `18.12.0`, `coverlet.collector` `10.1.1`, `NUnit3TestAdapter` `6.4.0`, `xunit.runner.visualstudio` `4.0.2`, `Inputty` `1.0.15`
  - The synthetic S3 server now verifies every authenticated request's SigV4 signature and signed-payload hash, so all synthetic suites prove the client signs correctly; it also supports `Range` requests, generated large objects, and a hashing upload sink
  - Added `Synthetic-Streaming` suites (both transport modes) covering seekable and non-seekable uploads, position and length handling, short streams, overload compatibility, ranges, early disposal, destination failures, and 64 MB transfers that assert the object is not buffered in memory
  - Added guard, internal-surface, and telemetry cases for the new APIs, and streaming cases to the live `ObjectLifecycle` suite
  - 146 -> 213 test cases; validated against MinIO and Less3

## v1.3.2 - 2026-11-18

- NuGet packaging fixes: Source Link (`PublishRepositoryUrl`, `EmbedUntrackedSources`, `ContinuousIntegrationBuild` on CI)

## v1.3.1 - 2026-10-03

- Upgraded `RestWrapper` from `3.2.0` to `3.3.1` (repeated response headers such as `Set-Cookie` are preserved as separate values; `Headers[name]` / `Get(name)` still return them comma-joined)
- Updated test dependencies: `Touchstone.Core` / `Touchstone.Cli` / `Touchstone.NunitAdapter` / `Touchstone.XunitAdapter` `0.1.12` -> `0.2.0`, `NUnit` `4.6.1` -> `5.0.0`, `NUnit.Analyzers` `4.14.0` -> `4.15.0`, `NUnit3TestAdapter` `6.2.0` -> `6.3.0`, `Microsoft.NET.Test.Sdk` `18.9.0` -> `18.10.1`, `coverlet.collector` `10.0.1` -> `10.1.0`
- Added a synthetic test verifying `Object.GetMetadataAsync` and `Object.GetAsync` parse correctly when the server returns repeated response headers

## v1.3.0 - 2026-10-02

- Added built-in observability through BCL `System.Diagnostics.Metrics.Meter` and `ActivitySource`, both named `S3Lite`, with no exporter dependency and near-zero cost when unobserved
- Added an `S3 <Operation>` client span per operation with `stage:sign`, `stage:send`, and `stage:response` child spans, explicit status, exception events, `aws.request_id`, and S3 error codes
- Added metrics: `s3lite.client.operation.duration`, `s3lite.client.operations`, `s3lite.client.active_operations`, `s3lite.client.stage.duration`, `s3lite.client.stages`, `s3lite.client.request.body.size`, `s3lite.client.response.body.size`, `s3lite.client.objects.listed`, `s3lite.client.batch_delete.objects`, `s3lite.client.batch_delete.size`, and `s3lite.build.info`
- Added W3C `traceparent` / `tracestate` injection on outbound requests, applied after signing so SigV4 is unaffected
- Added `TelemetrySettings` (`Enable`, `EnableMetrics`, `EnableTraces`, `PropagateContext`, `IncludeObjectKeys`), `S3Client.Telemetry`, `S3Client.WithTelemetry`, and the `S3LiteTelemetryNames` constants class
- Added `System.Diagnostics.DiagnosticSource` 10.0.12 as a dependency for the `netstandard2.0` and `netstandard2.1` targets only
- Added `TELEMETRY.md` and an importable Grafana dashboard at `Assets/grafana/s3lite-client.json`
- Added a Touchstone `Telemetry` suite covering every operation, outcome, failure path, propagation, toggles, and label cardinality

## v1.2.3 - 2026-08-30

- Added `Object.DeleteMultipleAsync` for S3 batch delete (`POST /{bucket}?delete`) with a `Content-MD5` header
- Two overloads: one accepting object keys (`IEnumerable<string>`) and one accepting `ObjectIdentifier` entries (for per-object version IDs)
- Added quiet mode and a `DeleteResult` return type reporting both deleted objects and per-object errors
- Added `ObjectIdentifier`, `DeleteMultipleRequest`, `DeleteResult`, `DeletedObject`, and `DeleteError` API objects
- Expanded the shared Touchstone suites with positive and negative batch-delete coverage (guards, synthetic internal/external transport, and live-endpoint)

## v1.2.0 - 2026-07-01

- Added reverse-proxy / gateway routing via `GatewayConfig` and `S3Client.WithGateway(GatewayConfig)`

## v1.1.0 - 2026-05-18

- Upgraded `RestWrapper` from `3.1.8` to `3.2.0`
- Added caller-supplied `HttpClient` support to `S3Client`
- Added `S3Client(HttpClient)` and `WithHttpClient(HttpClient)` entry points
- Reworked automated testing around Touchstone with a shared descriptor project
- Added `Test.Xunit` and `Test.Nunit` runner projects
- Expanded the README with clearer setup guidance, API examples, and test-runner documentation

## v1.0.x

- Initial release
- Anonymous access support for public buckets
