namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Sockets;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteSyntheticConstants;
    using static Test.Shared.S3LiteSyntheticHarness;
    using static Test.Shared.S3LiteTestHelpers;
    using static Test.Shared.S3LiteTestSuites;

    /// <summary>
    /// Telemetry suite: per-operation spans, metrics, and error classification.
    /// </summary>
    internal static class S3LiteTelemetryOperationTests
    {
        internal static async Task TestTelemetryEveryOperationAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.External, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    string bucket = GenerateBucketName();
                    string key = GenerateObjectKey();

                    await client.Service.ListBucketsAsync(token: ct).ConfigureAwait(false);
                    await client.Bucket.WriteAsync(bucket, server.Region, token: ct).ConfigureAwait(false);
                    await client.Bucket.ExistsAsync(bucket, token: ct).ConfigureAwait(false);
                    await client.Object.WriteAsync(bucket, key, GetBytes("payload"), "text/plain", token: ct).ConfigureAwait(false);
                    await client.Object.ExistsAsync(bucket, key, token: ct).ConfigureAwait(false);
                    await client.Object.GetMetadataAsync(bucket, key, token: ct).ConfigureAwait(false);
                    await client.Object.GetAsync(bucket, key, token: ct).ConfigureAwait(false);
                    await client.Bucket.ListAsync(bucket, token: ct).ConfigureAwait(false);
                    await client.Object.DeleteAsync(bucket, key, token: ct).ConfigureAwait(false);
                    await client.Object.WriteAsync(bucket, key, GetBytes("payload"), "text/plain", token: ct).ConfigureAwait(false);
                    await client.Object.DeleteMultipleAsync(bucket, new[] { key }, token: ct).ConfigureAwait(false);
                    await client.Bucket.DeleteAsync(bucket, token: ct).ConfigureAwait(false);

                    Dictionary<string, int> expectedCounts = new Dictionary<string, int>
                    {
                        { S3LiteTelemetryNames.OperationListBuckets, 1 },
                        { S3LiteTelemetryNames.OperationCreateBucket, 1 },
                        { S3LiteTelemetryNames.OperationHeadBucket, 1 },
                        { S3LiteTelemetryNames.OperationPutObject, 2 },
                        { S3LiteTelemetryNames.OperationHeadObject, 2 },
                        { S3LiteTelemetryNames.OperationGetObject, 1 },
                        { S3LiteTelemetryNames.OperationListObjects, 1 },
                        { S3LiteTelemetryNames.OperationDeleteObject, 1 },
                        { S3LiteTelemetryNames.OperationDeleteObjects, 1 },
                        { S3LiteTelemetryNames.OperationDeleteBucket, 1 }
                    };

                    HashSet<string> responseStageOps = new HashSet<string>
                    {
                        S3LiteTelemetryNames.OperationListBuckets,
                        S3LiteTelemetryNames.OperationGetObject,
                        S3LiteTelemetryNames.OperationListObjects,
                        S3LiteTelemetryNames.OperationDeleteObjects
                    };

                    foreach (KeyValuePair<string, int> expected in expectedCounts)
                    {
                        string op = expected.Key;
                        List<Activity> spans = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + op);
                        AssertEqual(expected.Value, spans.Count, "span count for " + op);

                        foreach (Activity span in spans)
                        {
                            AssertEqual(ActivityKind.Client.ToString(), span.Kind.ToString(), "span kind for " + op);
                            AssertEqual(ActivityStatusCode.Ok.ToString(), span.Status.ToString(), "span status for " + op);
                            AssertEqual("aws-api", span.GetTagItem(S3LiteTelemetryNames.AttributeRpcSystem) as string, "rpc.system for " + op);
                            AssertEqual(op, span.GetTagItem(S3LiteTelemetryNames.AttributeRpcMethod) as string, "rpc.method for " + op);
                            AssertEqual(S3LiteTelemetryNames.OutcomeSuccess, span.GetTagItem(S3LiteTelemetryNames.AttributeOutcome) as string, "span outcome for " + op);
                            AssertEqual(server.Hostname, span.GetTagItem(S3LiteTelemetryNames.AttributeServerAddress) as string, "server.address for " + op);
                            AssertEqual("signed", span.GetTagItem(S3LiteTelemetryNames.AttributeAuthMode) as string, "auth mode for " + op);
                            AssertNotNull(span.GetTagItem(S3LiteTelemetryNames.AttributeHttpStatusCode), "status code tag for " + op);
                            AssertEqual(capture.TraceId.ToString(), span.TraceId.ToString(), "trace id for " + op);

                            List<Activity> children = capture.Activities.Where(a => a.ParentSpanId == span.SpanId).ToList();
                            AssertTrue(children.Any(c => c.DisplayName == "stage:sign"), "stage:sign span expected for " + op);
                            AssertTrue(children.Any(c => c.DisplayName == "stage:send"), "stage:send span expected for " + op);
                            AssertEqual(responseStageOps.Contains(op), children.Any(c => c.DisplayName == "stage:response"), "stage:response presence for " + op);
                        }

                        List<S3LiteCapturedMeasurement> counts = capture.For(S3LiteTelemetryNames.Operations)
                            .Where(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == op).ToList();
                        AssertEqual(expected.Value, (int)counts.Sum(m => m.Value), "operations counter for " + op);
                        AssertTrue(counts.All(m => m.Tag(S3LiteTelemetryNames.AttributeOutcome) == S3LiteTelemetryNames.OutcomeSuccess), "success outcome for " + op);
                        AssertTrue(counts.All(m => m.Tag(S3LiteTelemetryNames.AttributeErrorType) == null), "no error.type on success for " + op);
                        AssertTrue(counts.All(m => m.Tag(S3LiteTelemetryNames.AttributeServerPort) == server.Port.ToString()), "server.port for " + op);

                        List<S3LiteCapturedMeasurement> durations = capture.For(S3LiteTelemetryNames.OperationDuration)
                            .Where(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == op).ToList();
                        AssertEqual(expected.Value, durations.Count, "duration samples for " + op);
                        AssertTrue(durations.All(m => m.Value >= 0 && m.Value < 60), "duration in seconds for " + op);
                        AssertTrue(durations.All(m => m.Unit == "s"), "duration unit for " + op);

                        List<S3LiteCapturedMeasurement> stages = capture.For(S3LiteTelemetryNames.StageDuration)
                            .Where(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == op).ToList();
                        AssertTrue(stages.Any(m => m.Tag(S3LiteTelemetryNames.AttributeStage) == S3LiteTelemetryNames.StageSign), "sign stage metric for " + op);
                        AssertTrue(stages.Any(m => m.Tag(S3LiteTelemetryNames.AttributeStage) == S3LiteTelemetryNames.StageSend), "send stage metric for " + op);
                        AssertEqual(responseStageOps.Contains(op), stages.Any(m => m.Tag(S3LiteTelemetryNames.AttributeStage) == S3LiteTelemetryNames.StageResponse), "response stage metric for " + op);
                    }

                    AssertTrue(capture.For(S3LiteTelemetryNames.Stages).All(m => m.Tag(S3LiteTelemetryNames.AttributeOutcome) == S3LiteTelemetryNames.OutcomeSuccess), "all stages succeed");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryExistsNotFoundAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    AssertFalse(await client.Object.ExistsAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct).ConfigureAwait(false), "missing object");
                    AssertFalse(await client.Bucket.ExistsAsync(SyntheticMissingBucketName, token: ct).ConfigureAwait(false), "missing bucket");

                    foreach (string op in new[] { S3LiteTelemetryNames.OperationHeadObject, S3LiteTelemetryNames.OperationHeadBucket })
                    {
                        Activity span = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + op).Single();
                        AssertEqual(ActivityStatusCode.Ok.ToString(), span.Status.ToString(), "span status for " + op);
                        AssertEqual(S3LiteTelemetryNames.OutcomeNotFound, span.GetTagItem(S3LiteTelemetryNames.AttributeOutcome) as string, "span outcome for " + op);

                        S3LiteCapturedMeasurement count = capture.For(S3LiteTelemetryNames.Operations).Single(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == op);
                        AssertEqual(S3LiteTelemetryNames.OutcomeNotFound, count.Tag(S3LiteTelemetryNames.AttributeOutcome), "metric outcome for " + op);
                    }
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryS3ErrorClassifiedAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.External, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    await AssertThrowsAsync<WebException>(() => client.Object.GetAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct)).ConfigureAwait(false);
                    await AssertThrowsAsync<WebException>(() => client.Bucket.ListAsync(SyntheticMissingBucketName, token: ct)).ConfigureAwait(false);
                    await AssertThrowsAsync<WebException>(() => client.Object.GetMetadataAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct)).ConfigureAwait(false);

                    AssertErrorRecorded(capture, S3LiteTelemetryNames.OperationGetObject, ErrorCode.NoSuchKey.ToString());
                    AssertErrorRecorded(capture, S3LiteTelemetryNames.OperationListObjects, ErrorCode.NoSuchBucket.ToString());

                    // HEAD responses carry no body, so the classifier falls back to the HTTP status code.
                    AssertErrorRecorded(capture, S3LiteTelemetryNames.OperationHeadObject, "404");

                    Activity getSpan = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationGetObject).Single();
                    AssertEqual(ErrorCode.NoSuchKey.ToString(), getSpan.GetTagItem(S3LiteTelemetryNames.AttributeS3ErrorCode) as string, "aws.s3.error_code");
                    ActivityEvent exceptionEvent = getSpan.Events.Single(e => e.Name == "exception");
                    AssertEqual(typeof(WebException).FullName, exceptionEvent.Tags.First(t => t.Key == "exception.type").Value as string, "exception.type");
                    AssertFalse(exceptionEvent.Tags.Any(t => t.Key == "exception.message"), "exception.message must be omitted when IncludeObjectKeys is false");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryAnonymousSkipsSignStageAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, false, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                    await AssertThrowsAsync<WebException>(() => client.Object.WriteAsync(SyntheticBucketName, "denied.txt", GetBytes("x"), token: ct)).ConfigureAwait(false);

                    AssertEqual(0, capture.Spans("stage:sign").Count, "sign spans in anonymous mode");
                    AssertFalse(capture.For(S3LiteTelemetryNames.StageDuration).Any(m => m.Tag(S3LiteTelemetryNames.AttributeStage) == S3LiteTelemetryNames.StageSign), "sign stage metric in anonymous mode");
                    Activity getSpan = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationGetObject).Single();
                    AssertEqual("anonymous", getSpan.GetTagItem(S3LiteTelemetryNames.AttributeAuthMode) as string, "auth mode");
                    AssertErrorRecorded(capture, S3LiteTelemetryNames.OperationPutObject, ErrorCode.AccessDenied.ToString());
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryConnectionFailureAsync(CancellationToken cancellationToken)
        {
            S3Client client = new S3Client()
                .WithHostname("127.0.0.1")
                .WithPort(GetUnusedPort())
                .WithProtocol(ProtocolEnum.Http)
                .WithRegion("us-test-1")
                .WithRequestStyle(RequestStyleEnum.PathStyle)
                .WithAccessKey("synthetic-access-key")
                .WithSecretKey("synthetic-secret-key");

            using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
            {
                bool threw = false;
                try
                {
                    await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: cancellationToken).ConfigureAwait(false);
                }
                catch (Exception)
                {
                    threw = true;
                }

                AssertTrue(threw, "A connection failure should surface to the caller.");

                Activity span = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationGetObject).Single();
                AssertEqual(ActivityStatusCode.Error.ToString(), span.Status.ToString(), "span status");
                AssertEqual(S3LiteTelemetryNames.OutcomeError, span.GetTagItem(S3LiteTelemetryNames.AttributeOutcome) as string, "span outcome");

                S3LiteCapturedMeasurement count = capture.For(S3LiteTelemetryNames.Operations).Single();
                AssertEqual(S3LiteTelemetryNames.OutcomeError, count.Tag(S3LiteTelemetryNames.AttributeOutcome), "metric outcome");
                AssertNotNull(count.Tag(S3LiteTelemetryNames.AttributeErrorType), "error.type");

                S3LiteCapturedMeasurement send = capture.For(S3LiteTelemetryNames.Stages).Single(m => m.Tag(S3LiteTelemetryNames.AttributeStage) == S3LiteTelemetryNames.StageSend);
                AssertEqual(S3LiteTelemetryNames.OutcomeError, send.Tag(S3LiteTelemetryNames.AttributeOutcome), "send stage outcome");
                Activity sendSpan = capture.Spans("stage:send").Single();
                AssertEqual(ActivityStatusCode.Error.ToString(), sendSpan.Status.ToString(), "send span status");
            }
        }

        internal static async Task TestTelemetryCancellationAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                using (CancellationTokenSource cts = new CancellationTokenSource())
                {
                    cts.Cancel();
                    await AssertThrowsAsync<OperationCanceledException>(() => client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: cts.Token)).ConfigureAwait(false);

                    S3LiteCapturedMeasurement count = capture.For(S3LiteTelemetryNames.Operations).Single();
                    AssertEqual(S3LiteTelemetryNames.OutcomeCancelled, count.Tag(S3LiteTelemetryNames.AttributeOutcome), "metric outcome");
                    Activity span = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationGetObject).Single();
                    AssertEqual(ActivityStatusCode.Error.ToString(), span.Status.ToString(), "span status");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryBatchDeleteAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    DeleteResult result = await client.Object.DeleteMultipleAsync(
                        SyntheticBucketName,
                        new[] { SyntheticFolderKeyOne, SyntheticFolderKeyTwo, SyntheticMissingObjectKey },
                        token: ct).ConfigureAwait(false);

                    int expectedFailed = result.Errors.Count;
                    int expectedDeleted = result.Deleted.Count;

                    List<S3LiteCapturedMeasurement> objects = capture.For(S3LiteTelemetryNames.BatchDeleteObjects);
                    AssertEqual(expectedDeleted, (int)objects.Where(m => m.Tag(S3LiteTelemetryNames.AttributeOutcome) == S3LiteTelemetryNames.OutcomeDeleted).Sum(m => m.Value), "deleted objects counter");
                    AssertEqual(expectedFailed, (int)objects.Where(m => m.Tag(S3LiteTelemetryNames.AttributeOutcome) == S3LiteTelemetryNames.OutcomeFailed).Sum(m => m.Value), "failed objects counter");
                    AssertTrue(objects.Where(m => m.Tag(S3LiteTelemetryNames.AttributeOutcome) == S3LiteTelemetryNames.OutcomeFailed).All(m => m.Tag(S3LiteTelemetryNames.AttributeErrorType) != null), "failed objects carry error.type");

                    S3LiteCapturedMeasurement size = capture.For(S3LiteTelemetryNames.BatchDeleteSize).Single();
                    AssertEqual(3, (int)size.Value, "batch size");

                    Activity span = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationDeleteObjects).Single();
                    AssertEqual(3, Convert.ToInt32(span.GetTagItem(S3LiteTelemetryNames.AttributeDeleteRequested)), "requested tag");
                    AssertEqual(expectedDeleted, Convert.ToInt32(span.GetTagItem(S3LiteTelemetryNames.AttributeDeleteDeleted)), "deleted tag");
                    AssertEqual(expectedFailed, Convert.ToInt32(span.GetTagItem(S3LiteTelemetryNames.AttributeDeleteFailed)), "failed tag");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryListAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, false, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    ListBucketResult result = await client.Bucket.ListAsync(SyntheticBucketName, maxKeys: 2, token: ct).ConfigureAwait(false);

                    S3LiteCapturedMeasurement listed = capture.For(S3LiteTelemetryNames.ObjectsListed).Single();
                    AssertEqual(result.Contents.Count, (int)listed.Value, "objects listed");

                    Activity span = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationListObjects).Single();
                    AssertEqual(result.Contents.Count, Convert.ToInt32(span.GetTagItem(S3LiteTelemetryNames.AttributeListCount)), "list count tag");
                    AssertEqual(result.IsTruncated, (bool)span.GetTagItem(S3LiteTelemetryNames.AttributeListTruncated)!, "list truncated tag");
                    AssertEqual(SyntheticBucketName, span.GetTagItem(S3LiteTelemetryNames.AttributeBucket) as string, "bucket tag");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryBodySizeAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    byte[] payload = new byte[4096];
                    string key = GenerateObjectKey();
                    await client.Object.WriteAsync(SyntheticBucketName, key, payload, token: ct).ConfigureAwait(false);
                    await client.Object.GetAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);

                    S3LiteCapturedMeasurement sent = capture.For(S3LiteTelemetryNames.RequestBodySize).Single(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == S3LiteTelemetryNames.OperationPutObject);
                    AssertEqual(4096, (int)sent.Value, "request body size");
                    AssertEqual("By", sent.Unit, "request body size unit");

                    S3LiteCapturedMeasurement received = capture.For(S3LiteTelemetryNames.ResponseBodySize).Single(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == S3LiteTelemetryNames.OperationGetObject);
                    AssertEqual(4096, (int)received.Value, "response body size");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryActiveOperationsBalancedAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    await Task.WhenAll(
                        client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct),
                        client.Object.GetAsync(SyntheticBucketName, SyntheticFolderKeyOne, token: ct),
                        client.Object.ExistsAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct)).ConfigureAwait(false);
                    await AssertThrowsAsync<WebException>(() => client.Object.GetAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct)).ConfigureAwait(false);

                    List<S3LiteCapturedMeasurement> active = capture.For(S3LiteTelemetryNames.ActiveOperations);
                    AssertEqual(4, active.Count(m => m.Value > 0), "increments");
                    AssertEqual(0, (int)active.Sum(m => m.Value), "net in-flight operations");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryStreamUploadAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    using (S3LitePatternStream source = new S3LitePatternStream(3000))
                    {
                        await client.Object.WriteAsync(SyntheticBucketName, GenerateObjectKey(), source, 3000, token: ct).ConfigureAwait(false);
                    }

                    Activity span = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationPutObject).Single();
                    AssertEqual(ActivityStatusCode.Ok.ToString(), span.Status.ToString(), "span status");
                    AssertEqual(S3LiteTelemetryNames.OutcomeSuccess, span.GetTagItem(S3LiteTelemetryNames.AttributeOutcome) as string, "span outcome");

                    List<Activity> children = capture.Activities.Where(a => a.ParentSpanId == span.SpanId).ToList();
                    AssertTrue(children.Any(c => c.DisplayName == "stage:sign"), "stage:sign span");
                    AssertTrue(children.Any(c => c.DisplayName == "stage:send"), "stage:send span");

                    S3LiteCapturedMeasurement sent = capture.For(S3LiteTelemetryNames.RequestBodySize).Single(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == S3LiteTelemetryNames.OperationPutObject);
                    AssertEqual(3000, (int)sent.Value, "request body size");

                    S3LiteCapturedMeasurement count = capture.For(S3LiteTelemetryNames.Operations).Single(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == S3LiteTelemetryNames.OperationPutObject);
                    AssertEqual(S3LiteTelemetryNames.OutcomeSuccess, count.Tag(S3LiteTelemetryNames.AttributeOutcome), "metric outcome");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryGetStreamCompletesOnDisposeAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.External, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    string span = S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationGetObject;
                    S3ObjectStream stream = await client.Object.GetStreamAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);

                    // While the caller holds the stream, the operation is still in flight.
                    AssertEqual(0, capture.Spans(span).Count, "completed GetObject spans before disposal");
                    AssertEqual(0, capture.For(S3LiteTelemetryNames.Operations).Count(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == S3LiteTelemetryNames.OperationGetObject), "GetObject operations before disposal");
                    AssertEqual(1, (int)capture.For(S3LiteTelemetryNames.ActiveOperations).Sum(m => m.Value), "in-flight operations before disposal");

                    using (StreamReader reader = new StreamReader(stream))
                    {
                        AssertEqual(SyntheticHelloContent, await reader.ReadToEndAsync().ConfigureAwait(false), "content");
                    }

                    Activity operation = capture.Spans(span).Single();
                    AssertEqual(ActivityStatusCode.Ok.ToString(), operation.Status.ToString(), "span status");
                    AssertEqual(S3LiteTelemetryNames.OutcomeSuccess, operation.GetTagItem(S3LiteTelemetryNames.AttributeOutcome) as string, "span outcome");

                    List<Activity> children = capture.Activities.Where(a => a.ParentSpanId == operation.SpanId).ToList();
                    AssertTrue(children.Any(c => c.DisplayName == "stage:sign"), "stage:sign span");
                    AssertTrue(children.Any(c => c.DisplayName == "stage:send"), "stage:send span");
                    AssertTrue(children.Any(c => c.DisplayName == "stage:response"), "stage:response span covering the body read");

                    S3LiteCapturedMeasurement received = capture.For(S3LiteTelemetryNames.ResponseBodySize).Single(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == S3LiteTelemetryNames.OperationGetObject);
                    AssertEqual(GetBytes(SyntheticHelloContent).Length, (int)received.Value, "response body size");

                    S3LiteCapturedMeasurement count = capture.For(S3LiteTelemetryNames.Operations).Single(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == S3LiteTelemetryNames.OperationGetObject);
                    AssertEqual(S3LiteTelemetryNames.OutcomeSuccess, count.Tag(S3LiteTelemetryNames.AttributeOutcome), "metric outcome");
                    AssertEqual(0, (int)capture.For(S3LiteTelemetryNames.ActiveOperations).Sum(m => m.Value), "in-flight operations after disposal");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryGetStreamErrorsAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    await AssertThrowsAsync<WebException>(() => client.Object.GetStreamAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct)).ConfigureAwait(false);
                    AssertErrorRecorded(capture, S3LiteTelemetryNames.OperationGetObject, ErrorCode.NoSuchKey.ToString());
                    AssertEqual(0, (int)capture.For(S3LiteTelemetryNames.ActiveOperations).Sum(m => m.Value), "in-flight operations after an S3 error");
                }

                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    using (S3LiteFailingWriteStream destination = new S3LiteFailingWriteStream())
                    {
                        await AssertThrowsAsync<IOException>(() => client.Object.GetToStreamAsync(SyntheticBucketName, SyntheticHelloKey, destination, token: ct)).ConfigureAwait(false);
                    }

                    AssertErrorRecorded(capture, S3LiteTelemetryNames.OperationGetObject, typeof(IOException).FullName!);
                    AssertEqual(0, (int)capture.For(S3LiteTelemetryNames.ActiveOperations).Sum(m => m.Value), "in-flight operations after a destination failure");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static void AssertErrorRecorded(S3LiteTelemetryCapture capture, string operation, string expectedErrorType)
        {
            Activity span = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + operation).Single();
            AssertEqual(ActivityStatusCode.Error.ToString(), span.Status.ToString(), "span status for " + operation);
            AssertEqual(S3LiteTelemetryNames.OutcomeError, span.GetTagItem(S3LiteTelemetryNames.AttributeOutcome) as string, "span outcome for " + operation);
            AssertEqual(expectedErrorType, span.GetTagItem(S3LiteTelemetryNames.AttributeErrorType) as string, "span error.type for " + operation);
            AssertTrue(span.Events.Any(e => e.Name == "exception"), "exception event for " + operation);

            S3LiteCapturedMeasurement count = capture.For(S3LiteTelemetryNames.Operations).Single(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == operation);
            AssertEqual(S3LiteTelemetryNames.OutcomeError, count.Tag(S3LiteTelemetryNames.AttributeOutcome), "metric outcome for " + operation);
            AssertEqual(expectedErrorType, count.Tag(S3LiteTelemetryNames.AttributeErrorType), "metric error.type for " + operation);

            S3LiteCapturedMeasurement duration = capture.For(S3LiteTelemetryNames.OperationDuration).Single(m => m.Tag(S3LiteTelemetryNames.AttributeOperation) == operation);
            AssertEqual(expectedErrorType, duration.Tag(S3LiteTelemetryNames.AttributeErrorType), "duration error.type for " + operation);
        }
    }
}
