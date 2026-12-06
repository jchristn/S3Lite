# Multipart Upload Plan (S3Lite v1.5.0)

| | |
|---|---|
| Branch | `feature/v1.5.0` |
| Target version | `1.5.0` (minor: additive, backward compatible). Explicitly requested by the maintainer, per `~/Code/Agents/requirements/VERSIONING.md` |
| Builds on | v1.4.0 streaming APIs (`BoundedReadStream`, the stream overload of `BuildRestResponse`) |
| Related | [Issue #1](https://github.com/jchristn/S3Lite/issues/1) (large objects) |
| Style authority | `~/Code/Agents/requirements/CODE_STYLE.md` (code style only; multitenancy, RBAC, and similar architecture requirements are out of scope) |

---

## 1. Goals and non-goals

### Goals

1. Upload objects larger than the 5 GB single-PUT limit (up to 5 TiB) using S3 multipart upload.
2. Keep memory flat: the default path streams one part at a time from any readable stream, seekable or not, with no buffering.
3. Offer opt-in parallel part uploads, only for sources that can be read concurrently: a file path or a caller-supplied stream factory.
4. Expose the low-level multipart calls publicly so callers can build resumable or custom workflows.
5. Abort the multipart upload on failure or cancellation so abandoned parts do not accrue storage.
6. Bring the whole repository (library and tests) into compliance with `CODE_STYLE.md` without breaking the public API.
7. Ship a full-library release: library, tests, docs, README, CHANGELOG, TELEMETRY.md, Grafana dashboard, NuGet package and symbols, merged to `main`.

### Non-goals (v1.5.0)

- **Retries.** S3Lite does not retry today and this release does not add retries, including per-part retries. Document this.
- Unknown-length uploads (every part needs a `Content-Length`; supporting unknown length requires buffering a part).
- `UploadPartCopy`, server-side copy, additional checksums (CRC32/CRC32C/SHA1/SHA256 trailers), SSE-C, presigned URLs.
- Automatic resume of an interrupted upload. The low-level APIs (`ListPartsAsync`, `UploadPartAsync`, `CompleteMultipartUploadAsync`) make resume possible for callers; a built-in resume helper is a possible follow-up.
- Any breaking change to existing APIs (style fixes must not rename or remove public members).

---

## 2. Background: the S3 multipart protocol

| Call | Request | Success response |
|---|---|---|
| CreateMultipartUpload | `POST /{bucket}/{key}?uploads` (content type and metadata headers go here) | `200`, `InitiateMultipartUploadResult` XML with `UploadId` |
| UploadPart | `PUT /{bucket}/{key}?partNumber={n}&uploadId={id}` with the part body | `200`, part `ETag` in the response header |
| CompleteMultipartUpload | `POST /{bucket}/{key}?uploadId={id}` with `CompleteMultipartUpload` XML (part numbers and ETags, ascending) | `200`, `CompleteMultipartUploadResult` XML. **Can also return `200` with an `<Error>` body**; this must be detected and thrown |
| AbortMultipartUpload | `DELETE /{bucket}/{key}?uploadId={id}` | `204` |
| ListParts | `GET /{bucket}/{key}?uploadId={id}[&part-number-marker=&max-parts=]` | `200`, `ListPartsResult` XML (paged) |
| ListMultipartUploads | `GET /{bucket}?uploads[&prefix=&key-marker=&upload-id-marker=&max-uploads=]` | `200`, `ListMultipartUploadsResult` XML (paged) |

AWS limits: part numbers 1 to 10,000; every part except the last is 5 MiB to 5 GiB; the last part can be smaller; the object is at most 5 TiB. S3-compatible servers can differ (for example in minimum part size), so the limits are configurable in S3Lite (section 4.3).

Both MinIO and Less3 implement all of the calls above (Less3: `S3_API.md`, "Multipart Operations").

---

## 3. Design decisions (fixed)

| Decision | Choice |
|---|---|
| Default execution | One part at a time, streamed from the caller's stream through `BoundedReadStream`. No buffering. |
| Parallelism | Opt-in through `MultipartUploadOptions.MaxConcurrentParts > 1`, and only for `UploadFileAsync` (file path) and `UploadFromFactoryAsync` (stream factory). Each in-flight part opens its own stream and seeks to its offset, so memory stays flat. Passing `MaxConcurrentParts > 1` to `UploadAsync(Stream)` throws `ArgumentException` rather than silently running sequentially. |
| Retries | None. A failed part fails the upload. |
| Failure handling | On any failure or cancellation after CreateMultipartUpload, call AbortMultipartUpload (when `AbortOnFailure` is true, the default) using a separate token bounded by `AbortTimeout`, then rethrow the **original** exception. If the abort itself fails, attach that failure and the upload ID to the original exception's `Data` (`"UploadId"`, `"AbortException"`) so the caller can clean up. |
| Single PUT vs multipart | `UploadAsync` uses one `PutObject` when `contentLength <= MultipartThreshold`; otherwise multipart. |
| Part signing | `UNSIGNED-PAYLOAD`, same as v1.4.0 stream uploads. Complete and Create bodies are small XML, signed normally. |
| Errors | Keep `WebException` with the existing `Data` keys (`StatusCode`, `ErrorCode`, `URL`, ...) for consistency with every other S3Lite API. A new exception type would be inconsistent; changing existing APIs to custom exceptions would be breaking. Document all thrown types with `<exception>` tags. |
| Overload naming | Distinct method names (`UploadAsync`, `UploadFileAsync`, `UploadFromFactoryAsync`) instead of overloads, because `UploadAsync(b, k, null, n)` would be ambiguous between `Stream` and `Func<Stream>`. Same reasoning as `GetToStreamAsync` in v1.4.0. |
| Telemetry | One `S3 <Operation>` span per HTTP call (as today), plus a parent `S3 MultipartUpload` span from `UploadAsync`/`UploadFileAsync`/`UploadFromFactoryAsync`. |
| API placement | A new `MultipartApis` class exposed as `S3Client.Multipart`, alongside `Service`, `Bucket`, and `Object`. Putting nine more methods on `ObjectApis` (747 lines today) would make it a god file (section 6, S19). The orchestration lives in an internal `MultipartUploader`. |
| Style | No `var`, no tuples, explicit types, one class or enum per file, usings inside the namespace, no partial classes, no god files. |

---

## 4. Public API (additive)

All new calls are on `client.Multipart` (`MultipartApis`). All signatures use explicit types. Every method validates arguments with guard clauses, accepts a `CancellationToken`, uses `ConfigureAwait(false)`, and documents its exceptions.

### 4.1 `MultipartApis`: low-level calls

```csharp
Task<string> CreateMultipartUploadAsync(
    string bucket, string key,
    string contentType = "application/octet-stream",
    NameValueCollection headers = null,
    CancellationToken token = default);

Task<CompletedPart> UploadPartAsync(
    string bucket, string key, string uploadId, int partNumber,
    Stream data, long contentLength,
    NameValueCollection headers = null,
    CancellationToken token = default);

Task<CompleteMultipartUploadResult> CompleteMultipartUploadAsync(
    string bucket, string key, string uploadId,
    IEnumerable<CompletedPart> parts,
    NameValueCollection headers = null,
    CancellationToken token = default);

Task AbortMultipartUploadAsync(
    string bucket, string key, string uploadId,
    NameValueCollection headers = null,
    CancellationToken token = default);

Task<ListPartsResult> ListPartsAsync(
    string bucket, string key, string uploadId,
    int? partNumberMarker = null, int maxParts = 1000,
    NameValueCollection headers = null,
    CancellationToken token = default);
```

- `UploadPartAsync` reads exactly `contentLength` bytes from the stream's current position (reusing `BoundedReadStream`), never disposes the stream, and returns the part number and ETag.
- `CompleteMultipartUploadAsync` sorts parts by part number, rejects duplicates and empty lists, and throws `WebException` when a `200` response carries an `<Error>` body.

### 4.2 `MultipartApis`: high-level calls

```csharp
Task<UploadResult> UploadAsync(
    string bucket, string key, Stream data, long contentLength,
    string contentType = "application/octet-stream",
    MultipartUploadOptions options = null,
    NameValueCollection headers = null,
    CancellationToken token = default);

Task<UploadResult> UploadFileAsync(
    string bucket, string key, string filePath,
    string contentType = "application/octet-stream",
    MultipartUploadOptions options = null,
    NameValueCollection headers = null,
    CancellationToken token = default);

Task<UploadResult> UploadFromFactoryAsync(
    string bucket, string key, Func<Stream> streamFactory, long contentLength,
    string contentType = "application/octet-stream",
    MultipartUploadOptions options = null,
    NameValueCollection headers = null,
    CancellationToken token = default);
```

- `UploadFromFactoryAsync`: each call to the factory must return a new readable, **seekable** stream over the same content; S3Lite seeks it to the part offset and disposes it after the part. Validated on first use (`ArgumentException` if not seekable/readable).
- `UploadFileAsync` opens one `FileStream` per in-flight part (`FileShare.Read`, async I/O) and uses the file length.

### 4.3 `MultipartApis`: bucket-scoped listing

```csharp
Task<ListMultipartUploadsResult> ListMultipartUploadsAsync(
    string bucket, string prefix = null,
    string keyMarker = null, string uploadIdMarker = null, int maxUploads = 1000,
    NameValueCollection headers = null,
    CancellationToken token = default);
```

### 4.4 New public types (one class per file)

| Type | Location | Purpose |
|---|---|---|
| `MultipartUploadOptions` | `src/S3Lite/MultipartUploadOptions.cs` | Settings, all with validated backing fields and documented default, minimum, and maximum. See below. |
| `MultipartUploadProgress` | `src/S3Lite/MultipartUploadProgress.cs` | Progress snapshot: `UploadId`, `BytesUploaded`, `TotalBytes`, `PartsCompleted`, `TotalParts`, `PartNumber`. |
| `UploadResult` | `src/S3Lite/UploadResult.cs` | `Bucket`, `Key`, `ETag`, `Size`, `IsMultipart`, `UploadId` (null for single PUT), `PartCount`, `PartSize`. |
| `CompletedPart` | `ApiObjects/CompletedPart.cs` | `PartNumber`, `ETag` (XML `Part` in the Complete request). |
| `CompleteMultipartUpload` | `ApiObjects/CompleteMultipartUpload.cs` | Complete request body. |
| `InitiateMultipartUploadResult` | `ApiObjects/InitiateMultipartUploadResult.cs` | Create response. |
| `CompleteMultipartUploadResult` | `ApiObjects/CompleteMultipartUploadResult.cs` | Complete response (`Location`, `Bucket`, `Key`, `ETag`). |
| `ListPartsResult`, `Part` | `ApiObjects/` (two files) | ListParts response. |
| `ListMultipartUploadsResult`, `MultipartUpload` | `ApiObjects/` (two files) | ListMultipartUploads response (`Upload` elements). |

`MultipartUploadOptions` properties (none are hard-coded constants, per CODE_STYLE.md):

| Property | Default | Min | Max | Notes |
|---|---|---|---|---|
| `MultipartThreshold` | 16 MiB | 0 | 5 GiB | At or below this, use a single PUT. 0 forces multipart. |
| `PartSize` | 8 MiB | `MinimumPartSize` | 5 GiB | Increased automatically (rounded up to 1 MiB) so the part count fits `MaximumPartCount`. |
| `MinimumPartSize` | 5 MiB | 1 byte | 5 GiB | S3 minimum; lower only for servers that allow it (used by tests). |
| `MaximumPartCount` | 10,000 | 1 | 10,000 | S3 maximum. |
| `MaxConcurrentParts` | 1 | 1 | 64 | Values above 1 only valid for file and factory sources. |
| `AbortOnFailure` | true | | | Abort the upload when any step fails or is cancelled. |
| `AbortTimeout` | 30 s | 1 s | 10 min | Bound on the abort call, which does not use the caller's (possibly cancelled) token. |
| `Progress` | null | | | `IProgress<MultipartUploadProgress>`, reported after each completed part. |

Part size algorithm (pure internal method, unit tested): `partSize = max(options.PartSize, ceil(contentLength / MaximumPartCount))`, rounded up to 1 MiB, then validated against 5 GiB; `contentLength` above `MaximumPartCount * 5 GiB` throws `ArgumentOutOfRangeException` with a message stating the limit.

---

## 5. Internal changes

1. **Query-string building.** Add an internal `BuildUrl` overload that accepts query parameters (an ordered list of name/value pairs in a small internal class, not tuples) and encodes names and values with RFC 3986 rules (`Helpers.UriEncode`). Value-less parameters (`uploads`, `delete`) are emitted as `?uploads`. Move `?delete` onto it. Encode `versionId` too (today it is appended raw; this is a bug fix, noted in the CHANGELOG).
2. **Signature compatibility.** Confirm that `AWSSignatureGenerator`'s canonical query string matches what S3/MinIO/Less3 compute for `?uploads`, `?uploadId=...&partNumber=...`, and encoded upload IDs. The synthetic server's signature verification (added in v1.4.0) catches mismatches; MinIO and Less3 runs confirm them.
3. **Per-request header copies (prerequisite bug fix).** Today `req.Headers = headers` stores the caller's collection, and `BuildRestResponse` then adds `x-amz-date` and `x-amz-content-sha256` to it, but only when absent. Reusing one collection for several requests, as the multipart orchestration must, would send a stale date and a stale payload hash, and signatures would fail. Every API must copy the caller's headers into a fresh collection per request. This also stops S3Lite from mutating caller-owned collections. Add a regression test that reuses one `NameValueCollection` across several calls.
4. **XML.** Add serialization for the new API objects (namespace `http://s3.amazonaws.com/doc/2006-03-01/`, matching existing types) and an `<Error>` detector for Complete responses.
5. **Orchestration.** Internal `MultipartUploader` class (one file) that owns part planning, the sequential loop, the bounded-concurrency loop (`SemaphoreSlim`, `Task.WhenAll`, first failure cancels the rest through a linked `CancellationTokenSource`), progress reporting (`Interlocked` counters), and abort-on-failure. Check `token.ThrowIfCancellationRequested()` before each part.
6. **Telemetry.** Add operation constants `CreateMultipartUpload`, `UploadPart`, `CompleteMultipartUpload`, `AbortMultipartUpload`, `ListParts`, `ListMultipartUploads`, `MultipartUpload` (parent). Add metrics `s3lite.client.multipart.parts` (counter, outcome label) and `s3lite.client.multipart.part.size` (histogram, bytes). Labels stay bounded (no keys, bucket names, or upload IDs on metrics). Upload ID goes on spans only.
7. **Documentation file churn.** `src/S3Lite/S3Lite.xml` is tracked but regenerated per target framework, so whichever framework builds last wins (the `net8.0`/`net10.0` builds include `Memory<byte>` overloads; `netstandard2.0` does not). Stop tracking it and let `GenerateDocumentationFile` emit one per framework into `bin/` (the package already takes them from there). Verify the `.nupkg` still contains `lib/<tfm>/S3Lite.xml` for all four frameworks.

---

## 6. Code style pass (CODE_STYLE.md)

A repository-wide pass over **library and test code**, done before the feature work so new code starts from a compliant baseline. Public API names and behavior must not change. Findings from the initial survey (2026-12-06) are listed; re-survey at the start and end of the phase.

| # | Rule | Current state | Action |
|---|---|---|---|
| S1 | Namespace first, usings inside it | 12 files have usings outside the namespace: `ApiObjects/Bucket.cs`, `ApiObjects/Buckets.cs`, `ApiObjects/ListAllMyBucketsResult.cs`, `Constants.cs`, `DebugSettings.cs`, `GatewayConfig.cs`, `Helpers.cs`, `ProtocolEnum.cs`, `RequestStyleEnum.cs`, `SerializationHelper.cs`, `ServiceApis.cs`, `SignatureVersionEnum.cs` | Move usings inside the namespace. |
| S2 | System usings first, alphabetical, then others alphabetical | Not verified everywhere | Normalize in every file. |
| S3 | One class or enum per file | `SerializationHelper.cs` (helper plus 5 nested converter classes); `Test.Shared/S3LiteTestStreams.cs` (3 classes) | Move each converter to its own internal file; split the test streams into `S3LiteHashingWriteStream.cs`, `S3LiteFailingWriteStream.cs`, `S3LiteNonSeekableStream.cs`. |
| S4 | Nullable reference types enabled | Enabled in test projects, not in `S3Lite.csproj` | Enable `<Nullable>enable</Nullable>` for all four target frameworks, annotate the public API, document nullability in XML comments, and resolve every warning. For `netstandard2.0`, avoid attributes it lacks (or add internal polyfills). Runtime behavior is unchanged; note the annotations in the CHANGELOG. |
| S5 | `<exception>` tags on public methods | Only 3 library files have any | Add `<exception>` tags to every public method (`ArgumentNullException`, `ArgumentException`, `ArgumentOutOfRangeException`, `WebException`, `EndOfStreamException`, `IOException`, `OperationCanceledException`, `ObjectDisposedException` as applicable). |
| S6 | Document defaults, minimums, maximums, and thread safety | Partial | Add to every configurable property (`S3Client`, `TelemetrySettings`, `GatewayConfig`, `DebugSettings`, `MultipartUploadOptions`) and thread-safety notes to `S3Client`, `S3ObjectStream`, and the new types. |
| S7 | Validated public members use explicit getters and setters with backing fields | Mostly compliant; audit needed | Audit `GatewayConfig`, `TelemetrySettings`, `DebugSettings`, `ObjectMetadata`, and the API objects. |
| S8 | No XML docs on private members/methods; private fields `_PascalCase` | Survey found no camelCase private fields | Verify by hand; remove any docs on private members. |
| S9 | No em-dashes anywhere | One in `README.md` (gateway section, "gateway host only") | Rewrite it; grep the repo for U+2014 before every commit. |
| S10 | `ConfigureAwait(false)`, `CancellationToken` on every async method, cancellation checks | Library compliant today | Keep it that way for new code; add cancellation checks in loops (pagination, part loops). |
| S11 | No `var`, no tuples | Compliant since v1.4.0 | Keep it that way; grep before every commit. |
| S12 | `.Any()` over `.Count() > 0`; `FirstOrDefault` with null checks where an element may be missing | Not verified | Audit library and tests. |
| S13 | Guard clauses; `ArgumentNullException.ThrowIfNull` on .NET 6+ or manual checks | Manual checks (required by `netstandard2.0`) | Keep manual checks; make sure every public entry point has them. |
| S14 | No `Console.WriteLine` in library code | Compliant | Keep it that way. |
| S15 | Build free of errors and warnings | 0 warnings today | Must remain 0 across all target frameworks after enabling nullable. |
| S16 | README accuracy | Reviewed for v1.4.0 | Re-review end to end at the end of the work. |
| S17 | Dispose pattern | `S3ObjectStream`, `BoundedReadStream` follow it | Apply to new disposable types; call `base.Dispose(disposing)`. |

| S18 | No partial classes (maintainer directive, 2026-12-06) | `S3LiteTestSuites` is one `partial` class across 6 files (`S3LiteTestSuites.cs`, `.Assertions.cs`, `.Guards.cs`, `.Streaming.cs`, `.Synthetic.cs`, `.Telemetry.cs`) | Replace with independent static classes, one per file: `S3LiteTestSuites` (registry only: builds the suite list), `S3LiteAssert`, `S3LiteTestHelpers`, `S3LiteLiveTests`, `S3LiteGuardTests`, `S3LiteInternalSurfaceTests`, `S3LiteSyntheticHarness`, `S3LiteSyntheticBucketTests`, `S3LiteSyntheticObjectTests`, `S3LiteSyntheticGatewayTests`, `S3LiteSyntheticServiceTests`, `S3LiteStreamingUploadTests`, `S3LiteStreamingDownloadTests`, `S3LiteStreamingInternalTests`, `S3LiteTelemetryTests`, plus the new multipart test classes. Suite IDs, case IDs, and case counts stay identical (compare the Touchstone results before and after). Add a check to the pre-commit greps: `git grep -n "partial class"` must return nothing. |
| S19 | No god files (maintainer directive, 2026-12-06) | `Test.Shared/S3LiteSyntheticServer.cs` 1454 lines, `S3LiteTestSuites.Synthetic.cs` 1126, `S3Client.cs` 1061, `S3LiteTestSuites.Streaming.cs` 896, `ObjectApis.cs` 747, `S3LiteTestSuites.Telemetry.cs` 709 | Rule: each file has one responsibility and stays under about 500 lines. Pure data files are exempt (`ApiObjects/ErrorCode.cs`, a documented enum). Splits: **`S3Client.cs`** keeps configuration and the fluent `With*` methods; request building (`BuildUrl`, `CombineGatewayPath`, `BuildRestRequest`) and sending (`BuildRestResponse`, signing, trace injection) move to an internal `S3RequestExecutor`; error construction (`WebExceptionBuilder`, status messages) to an internal `S3ErrorBuilder`; hashing and hex helpers to an internal `S3Hashing`. **`ObjectApis.cs`** must not grow: multipart goes to `MultipartApis`, and repeated request and telemetry boilerplate is factored into the executor if that brings it under the limit. **`S3LiteSyntheticServer.cs`** becomes a host (listener, dispatch, seeding) plus `S3LiteSyntheticStore` (state), `S3LiteSyntheticSignatureValidator`, `S3LiteSyntheticResponder` (XML and error responses), and one handler class each for service, bucket, object, and multipart requests. **Test suites**: see S18. Re-measure with `wc -l` at the end of Phase 1 and Phase 7. |

Out of scope for this pass (would be breaking or are architecture rules): converting `WebException` to custom exception types, the Result pattern, renaming public members, multitenancy, RBAC.

---

## 7. Test plan

All test projects build for `net8.0` and `net10.0`; run `Test.Automated` (both frameworks), `Test.Xunit`, and `Test.Nunit`.

### 7.1 Synthetic server additions (`Test.Shared/S3LiteSyntheticServer.cs`)

- Multipart state guarded by `ReaderWriterLockSlim`: uploads by ID, parts written to a **per-upload temp directory** (not memory, so large and parallel tests do not distort allocation measurements), deleted on complete, abort, and server dispose.
- Implement all six calls with realistic responses, including the multipart ETag format (`"<md5-of-part-md5s>-<count>"`).
- Error cases: `NoSuchUpload`, `InvalidPart` (unknown part or wrong ETag), `InvalidPartOrder`, `EntityTooSmall` (configurable server minimum part size), `MalformedXML`.
- Fault injection: fail a chosen part number with 500; make Complete return `200` with an `<Error>` body; delay parts (to test concurrency and cancellation).
- Observability for tests: count of concurrent in-flight part requests (peak), abort calls received, parts received per upload.
- Signature verification (from v1.4.0) stays on for every authenticated request, which validates the new query strings.

### 7.2 New and extended suites

| Suite | Cases (both transport modes where applicable) |
|---|---|
| `Guards` | Argument validation for all new methods and option setters (null/empty bucket, key, uploadId, stream, factory, path; part number 0 and 10,001; negative length; `MaxConcurrentParts > 1` with a plain stream; missing file). |
| `InternalSurface` | Part-size planning (threshold boundary, auto-grow to fit 10,000 parts, 1 MiB rounding, 5 TiB limit); query-string building and encoding (`uploads`, `uploadId` with reserved characters, `versionId` encoding); XML round-trips for every new API object; Complete `<Error>` detection; header copy (caller collection not mutated). |
| `Synthetic-Multipart-Internal` / `-External` | Low-level create, parts, complete; abort; list parts (with paging); list uploads (with prefix and paging); `UploadAsync` below and above the threshold; non-seekable stream; stream positioned mid-way; exact multiple of the part size and a remainder part; part-size auto-growth; progress reports monotonic and complete; failure on part N triggers abort and rethrows the original error; abort failure recorded in `Data`; cancellation mid-upload aborts and throws `OperationCanceledException`; Complete `200` with error throws; `UploadFileAsync` and `UploadFromFactoryAsync` with `MaxConcurrentParts` 1 and 4 (peak concurrency observed, never above the setting, content intact); factory returning a non-seekable stream throws; reusing one headers collection across calls works. |
| `Synthetic-Multipart` (large) | 64 MiB sequential `UploadAsync` from `S3LitePatternStream` with 8 MiB parts: content hash matches, process allocation stays under a quarter of the object size (same approach as v1.4.0). 64 MiB `UploadFileAsync` with 4 concurrent parts from a temp file: hash matches, allocation bounded. |
| `Telemetry` | Parent `MultipartUpload` span with child operation spans; part counter and part-size histogram; abort recorded on failure; labels bounded (no upload ID or key on metrics). |
| `ObjectLifecycle` (live) | `UploadAsync` of 5 MiB + 5 MiB + 12,345-byte tail from a non-seekable stream, verified with `GetToStreamAsync` and a hash; low-level flow with explicit parts; abort then `ListMultipartUploadsAsync` no longer lists it; `UploadFileAsync` with concurrency 3; cleanup of all keys and any stray uploads under the run prefix. |

Existing tests must keep passing unchanged except for the deliberate fixes (header copying, `versionId` encoding).

### 7.3 Live validation in ephemeral Docker containers

**Codified, not ad hoc (maintainer requirement, 2026-12-06).** Live validation against MinIO and Less3 must be reproducible by anyone, in two ways:

1. **Harness:** `Test.Automated --docker <minio|less3|all>` checks for a working Docker CLI and daemon. If they are missing, it exits non-zero with a clear message. It never silently skips. It then starts each server in a throwaway container on a free `127.0.0.1` port, waits for health, prepares it (creates the MinIO bucket; for Less3, generates `system.json` with `ValidateSignatures` set to true), runs the full suite against it, and always removes the container and scratch files, even on failure or Ctrl+C. Images can be overridden (`--minio-image`, `--less3-image`), with documented defaults. The orchestration lives in `Test.Shared`, one class per server (`S3LiteDockerMinio`, `S3LiteDockerLess3`) plus a small `S3LiteDocker` CLI wrapper, so the xUnit and NUnit hosts can reuse it later.
2. **Documentation:** the README "Automated Testing" section documents the one-command harness and the equivalent manual `docker run` steps below, plus the known Less3 empty-object issue.

The manual equivalent:

Run both servers in throwaway containers on non-default ports; remove them when done. Use `127.0.0.1` for all loopback URLs.

```bash
SCRATCH=<session scratch directory>

# MinIO. Docker Hub minio/minio and quay.io no longer serve images; use the community build
# (pgsty/minio) or another maintained MinIO image available at the time.
docker run -d --rm --name s3lite-minio -p 19000:9000 \
  -e MINIO_ROOT_USER=s3liteadmin -e MINIO_ROOT_PASSWORD=s3litesecret123 \
  pgsty/minio:RELEASE.2026-08-04T00-00-00Z server /data
curl -s --retry 20 --retry-connrefused --retry-delay 1 http://127.0.0.1:19000/minio/health/live
docker exec s3lite-minio sh -c 'mc alias set local http://127.0.0.1:9000 s3liteadmin s3litesecret123 && mc mb local/s3lite-test'

# Less3, with signature validation enabled (its generated default is false)
mkdir -p $SCRATCH/less3/{db,logs,temp,disk}
docker run -d --name s3lite-less3-init jchristn77/less3:latest
docker cp s3lite-less3-init:/app/system.json $SCRATCH/less3/system.json && docker rm -f s3lite-less3-init
sed -i '' 's/"ValidateSignatures": false/"ValidateSignatures": true/' $SCRATCH/less3/system.json
docker run -d --rm --name s3lite-less3 -p 18000:8000 \
  -v $SCRATCH/less3/system.json:/app/system.json -v $SCRATCH/less3/db:/app/db \
  -v $SCRATCH/less3/logs:/app/logs -v $SCRATCH/less3/temp:/app/temp -v $SCRATCH/less3/disk:/app/disk \
  jchristn77/less3:latest
curl -s --retry 20 --retry-all-errors --retry-delay 2 http://127.0.0.1:18000/healthz

# Run the full suite against each (both frameworks)
dotnet run -f net10.0 --project src/Test.Automated -- -e 127.0.0.1 -p 19000 -r us-east-1 --http --path-style -a s3liteadmin -s s3litesecret123 -b s3lite-test
dotnet run -f net10.0 --project src/Test.Automated -- -e 127.0.0.1 -p 18000 -r us-west-1 --http --path-style -a default -s default -b default

# Tear down
docker rm -f s3lite-minio s3lite-less3
```

Known issue: Less3 4.1.1 never releases the object lock after a GET of a zero-byte object, so a later DELETE returns 500 after 15 s and the `ObjectLifecycle` `CleanupObjects` case fails for the empty-object keys. It reproduces with plain `curl --aws-sigv4` and on S3Lite v1.3.2. Re-check against the Less3 image in use; if still present, record it in the results and do not treat it as an S3Lite regression. Any other failure blocks the release.

Also watch for Less3 differences in multipart behavior (minimum part size enforcement, ETag format, ListParts paging) and record them in the README test section if found.

---

## 8. Documentation

- **README.md:** exactly one "New in {version}" section, for v1.5.0. Remove the existing "New in v1.4.0", "v1.3.1", "v1.3.0", "v1.2.3", and "v1.2.0" sections (all are already covered in CHANGELOG.md, which "Version History" links to); a "Multipart Uploads" section (when to use `UploadAsync` vs `WriteAsync`, sequential default, opt-in parallelism with file/factory sources and the memory implications, options table with defaults and limits, progress, abort-on-failure behavior, no retries, low-level API example for resumable uploads, a bucket lifecycle rule recommendation for incomplete uploads); update "Common Operations", "Key Client Properties" if needed, and the testing section (new suites, Docker validation). Fix the em-dash (S9). Full accuracy review.
- **CHANGELOG.md:** v1.5.0 entry listing new APIs, the header-copy and `versionId` encoding fixes, nullable annotations, style changes, dependency updates, and test additions with the new case count.
- **TELEMETRY.md:** new operations, the parent span, the new metrics, API-to-operation mapping.
- **Assets/grafana/s3lite-client.json:** add the multipart operations to operation panels and variables, plus panels for the part counter and part-size histogram.
- **XML docs:** every public member, with exceptions, defaults/min/max, nullability, and thread safety.
- **`S3Lite.csproj`:** `Version` 1.5.0, `PackageReleaseNotes`, tags (`multipart`).

---

## 9. Phases and checklist

Commit at the end of each phase on `feature/v1.5.0`. Before each commit: build with 0 warnings, run the synthetic suites, and grep for `var`, tuples, `partial class`, and em-dashes, and check file lengths.

### Phase 0: Setup
- [x] Branch `feature/v1.5.0` from `main` (done when this plan was written).
- [x] Update NuGet dependencies to latest stable (library and tests); verify Touchstone packages resolve together.
- [x] Baseline: run all hosts and record the test count.

### Phase 1: Code style pass (section 6)
- [x] S1 to S19, library and tests (S18 and S19 are structural: do them first, and verify the suite IDs, case IDs, and counts are unchanged).
- [x] S1 to S17 remaining items. Enable nullable in the library and reach 0 warnings.
- [x] Stop tracking `src/S3Lite/S3Lite.xml` (section 5, item 7) and verify the package contents.
- [x] All existing tests pass; no public API changes (compare the public surface before and after, for example with a reflection dump of public types and members).

### Phase 2: Prerequisites
- [x] Per-request header copies, with a regression test.
- [x] Query-string builder and encoding; move `?delete`; encode `versionId`.

### Phase 3: Low-level multipart APIs
- [x] API objects (one class per file) and XML serialization.
- [x] `CreateMultipartUploadAsync`, `UploadPartAsync`, `CompleteMultipartUploadAsync` (with `<Error>` detection), `AbortMultipartUploadAsync`, `ListPartsAsync`, `ListMultipartUploadsAsync`.
- [x] Synthetic server multipart support (section 7.1).
- [x] Guard, internal, and synthetic low-level tests.

### Phase 4: High-level uploads
- [x] `MultipartUploadOptions`, `MultipartUploadProgress`, `UploadResult`.
- [x] Internal `MultipartUploader`: part planning, sequential path, concurrent path, progress, abort-on-failure, cancellation.
- [x] `UploadAsync`, `UploadFileAsync`, `UploadFromFactoryAsync`.
- [x] Synthetic high-level tests including large and allocation tests.

### Phase 5: Telemetry
- [x] Operation constants, parent span, metrics; telemetry tests; TELEMETRY.md; Grafana dashboard.

### Phase 6: Live validation
- [x] Extend `ObjectLifecycle` (section 7.2). Implemented as a separate live `MultipartLifecycle` suite to keep files under 500 lines.
- [x] Implement `--docker` orchestration in the harness (section 7.3) and document it plus the manual steps in the README.
- [x] MinIO and Less3 runs through `--docker all`, on both frameworks; record the results. net8.0 and net10.0: MinIO 281/281; Less3 280/281 (only the known zero-byte lock defect in `CleanupObjects`). MinIO matches `ListMultipartUploads` prefixes only against the full key, so the live tests list by exact key.

### Phase 7: Documentation
- [x] README, CHANGELOG, TELEMETRY.md, XML docs, csproj version and release notes (section 8).
- [x] Final style re-survey (section 6), full README accuracy review.

### Phase 8: Release, merge, archive
1. [ ] Full verification: Release build with 0 warnings for all four target frameworks; `Test.Automated` (net8.0 and net10.0), `Test.Xunit`, `Test.Nunit`; MinIO and Less3 live runs.
2. [ ] Archive finished plans: `mkdir -p archive && git mv MULTIPART_UPLOAD_PLAN.md archive/` (and any other completed `*_PLAN.md` files at the repository root), then commit on `feature/v1.5.0`.
3. [ ] Merge to `main`: `git checkout main && git pull --ff-only && git merge --no-ff feature/v1.5.0` (resolve nothing silently; stop and ask on conflicts).
4. [ ] Build the package **from the merged `main` commit**, so Source Link and the nuspec `repository commit` point at a commit on `main`: `dotnet build -c Release src/S3Lite/S3Lite.csproj`. Confirm `S3Lite.1.5.0.nupkg` and `S3Lite.1.5.0.snupkg` exist, contain all four target frameworks with `.dll`, `.xml`, and `.pdb`, and that the nuspec lists the merged commit.
5. [ ] Confirm 1.5.0 is not already on NuGet, then publish both packages: `dotnet nuget push S3Lite.1.5.0.nupkg --api-key <key> --source https://api.nuget.org/v3/index.json` (the `.snupkg` is pushed automatically). The API key is supplied by the maintainer at publish time; never write it to a file, script, commit, or log.
6. [ ] Push: `git push origin main` and `git push origin feature/v1.5.0`. Keep the feature branch unless the maintainer asks to delete it. Tagging `v1.5.0` is optional; ask first (the repository has no tags today).
7. [ ] Verify the package page shows 1.5.0 and that symbols were accepted.
8. [ ] Draft a short comment for issue #1 announcing multipart support.

---

## 10. Definition of done

- All new APIs implemented with full XML documentation and `<exception>` tags; no breaking changes.
- Repository compliant with `CODE_STYLE.md` (section 6), with no partial classes and no file over about 500 lines except documented data files, 0 build warnings on all target frameworks, nullable enabled in the library.
- All synthetic suites pass on both frameworks and all hosts; MinIO passes fully; Less3 passes except any documented, independently reproduced Less3 defect.
- README, CHANGELOG, TELEMETRY.md, Grafana dashboard, and package metadata updated and accurate.
- This plan moved to `archive/`; `feature/v1.5.0` merged to `main`; S3Lite 1.5.0 package and symbols published from the merged commit; `main` pushed.

## 11. Risks and mitigations

| Risk | Mitigation |
|---|---|
| Canonical query-string differences break signatures for `?uploads` or encoded upload IDs | Synthetic signature verification plus MinIO and Less3 (signature validation on) for every call. |
| Server differences (minimum part size, ETag format, paging) | Configurable limits; record differences found in Less3/MinIO; tests use generous part sizes on live servers. |
| Abort after cancellation uses a cancelled token | Abort uses its own token bounded by `AbortTimeout`. |
| Nullable annotations surface warnings for consumers | Annotate accurately (no blanket `!`); note in CHANGELOG; no runtime change. |
| Style pass accidentally changes the public API | Compare the public surface before and after Phase 1; no renames. |
| Parallel uploads oversubscribe memory or sockets | Concurrency capped by option (max 64); each part streams from its own source with no buffering. |

## 12. Estimate

| Phase | Effort |
|---|---|
| 0 to 1: setup and style pass (including nullable) | ~1 day |
| 2 to 3: prerequisites and low-level APIs with server support | ~1.5 days |
| 4: high-level uploads | ~1 day |
| 5 to 7: telemetry, live validation, docs | ~1 day |
| 8: release | ~0.25 day |
