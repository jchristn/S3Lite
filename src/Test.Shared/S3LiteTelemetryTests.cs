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
    using static Test.Shared.S3LiteTelemetryMultipartTests;
    using static Test.Shared.S3LiteTelemetryOperationTests;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Telemetry suite: settings, naming, labels, and context propagation.
    /// </summary>
    internal static class S3LiteTelemetryTests
    {
        internal static TestSuiteDescriptor BuildTelemetrySuite()
        {
            string suiteId = "Telemetry";

            return new TestSuiteDescriptor(
                suiteId,
                "Metrics and traces emitted on the S3Lite meter and activity source",
                new[]
                {
                    new TestCaseDescriptor(suiteId, "NamesAreStable", "Meter, activity source, and instrument names match the documented contract", ct => TestTelemetryNamesAreStableAsync(ct)),
                    new TestCaseDescriptor(suiteId, "DefaultSettings", "TelemetrySettings defaults are enabled with object keys off, and null is rejected", ct => TestTelemetryDefaultSettingsAsync(ct)),
                    new TestCaseDescriptor(suiteId, "NoListenerDoesNotThrow", "Operations succeed and fail normally when nothing subscribes", ct => TestTelemetryNoListenerDoesNotThrowAsync(ct)),
                    new TestCaseDescriptor(suiteId, "DisabledEmitsNothing", "Telemetry.Enable = false emits no spans, metrics, or traceparent", ct => TestTelemetryDisabledEmitsNothingAsync(ct)),
                    new TestCaseDescriptor(suiteId, "EveryOperationEmitsSpanAndMetrics", "Every S3 operation emits a client span, stage spans, duration, counter, and stage metrics", ct => TestTelemetryEveryOperationAsync(ct)),
                    new TestCaseDescriptor(suiteId, "ExistsNotFoundOutcome", "Existence checks that return 404 record outcome not_found with an Ok span", ct => TestTelemetryExistsNotFoundAsync(ct)),
                    new TestCaseDescriptor(suiteId, "S3ErrorClassified", "S3 error responses record outcome error, error.type = S3 error code, and an Error span with an exception event", ct => TestTelemetryS3ErrorClassifiedAsync(ct)),
                    new TestCaseDescriptor(suiteId, "AnonymousSkipsSignStage", "Anonymous requests skip the sign stage and classify AccessDenied", ct => TestTelemetryAnonymousSkipsSignStageAsync(ct)),
                    new TestCaseDescriptor(suiteId, "ConnectionFailure", "Connection failures record outcome error and a failed send stage", ct => TestTelemetryConnectionFailureAsync(ct)),
                    new TestCaseDescriptor(suiteId, "Cancellation", "Cancelled operations record outcome cancelled", ct => TestTelemetryCancellationAsync(ct)),
                    new TestCaseDescriptor(suiteId, "BatchDeleteDomainMetrics", "DeleteObjects records per-object deleted/failed counts and batch size", ct => TestTelemetryBatchDeleteAsync(ct)),
                    new TestCaseDescriptor(suiteId, "ListDomainMetrics", "ListObjectsV2 records objects listed and page attributes", ct => TestTelemetryListAsync(ct)),
                    new TestCaseDescriptor(suiteId, "BodySizeMetrics", "Request and response body sizes are recorded in bytes", ct => TestTelemetryBodySizeAsync(ct)),
                    new TestCaseDescriptor(suiteId, "StreamUploadRecorded", "A streamed PutObject records its span, stages, and request body size from contentLength", ct => TestTelemetryStreamUploadAsync(ct)),
                    new TestCaseDescriptor(suiteId, "GetStreamCompletesOnDispose", "A GetStreamAsync operation stays in flight until the stream is disposed, then records success and a response stage", ct => TestTelemetryGetStreamCompletesOnDisposeAsync(ct)),
                    new TestCaseDescriptor(suiteId, "GetStreamErrorClassified", "GetStreamAsync S3 errors and GetToStreamAsync destination failures record outcome error", ct => TestTelemetryGetStreamErrorsAsync(ct)),
                    new TestCaseDescriptor(suiteId, "ActiveOperationsBalanced", "The in-flight operations counter returns to zero", ct => TestTelemetryActiveOperationsBalancedAsync(ct)),
                    new TestCaseDescriptor(suiteId, "ContextPropagation", "W3C traceparent is injected (unsigned) and can be disabled", ct => TestTelemetryContextPropagationAsync(ct)),
                    new TestCaseDescriptor(suiteId, "ObjectKeysOptIn", "Object keys appear on spans only when IncludeObjectKeys is true, and never on metrics", ct => TestTelemetryObjectKeysOptInAsync(ct)),
                    new TestCaseDescriptor(suiteId, "MetricsOnlyAndTracesOnly", "EnableMetrics and EnableTraces toggle each signal independently", ct => TestTelemetryTogglesAsync(ct)),
                    new TestCaseDescriptor(suiteId, "BuildInfoGauge", "s3lite.build.info reports 1 with the assembly version", ct => TestTelemetryBuildInfoAsync(ct)),
                    new TestCaseDescriptor(suiteId, "LabelsAreBounded", "Metric labels never carry bucket names, keys, or request IDs", ct => TestTelemetryLabelsAreBoundedAsync(ct)),
                    new TestCaseDescriptor(suiteId, "MultipartParentSpan", "Multipart uploads emit a MultipartUpload span that parents the create, part, and complete spans", ct => TestMultipartParentSpanAsync(ct)),
                    new TestCaseDescriptor(suiteId, "MultipartPartMetrics", "Multipart uploads record part counts and sizes with bounded labels", ct => TestMultipartPartMetricsAsync(ct)),
                    new TestCaseDescriptor(suiteId, "MultipartFailureRecorded", "A failed multipart upload records a failed part, an aborted error span, and the abort span", ct => TestMultipartFailureRecordedAsync(ct))
                });
        }

        internal static Task TestTelemetryNamesAreStableAsync(CancellationToken cancellationToken)
        {
            AssertEqual("S3Lite", S3LiteTelemetryNames.MeterName, "meter name");
            AssertEqual("S3Lite", S3LiteTelemetryNames.ActivitySourceName, "activity source name");
            AssertEqual("s3lite.client.operation.duration", S3LiteTelemetryNames.OperationDuration, "operation duration name");
            AssertEqual("s3lite.client.operations", S3LiteTelemetryNames.Operations, "operations name");
            AssertEqual("s3lite.client.active_operations", S3LiteTelemetryNames.ActiveOperations, "active operations name");
            AssertEqual("s3lite.client.stage.duration", S3LiteTelemetryNames.StageDuration, "stage duration name");
            AssertEqual("s3lite.client.stages", S3LiteTelemetryNames.Stages, "stages name");
            AssertEqual("s3lite.client.request.body.size", S3LiteTelemetryNames.RequestBodySize, "request size name");
            AssertEqual("s3lite.client.response.body.size", S3LiteTelemetryNames.ResponseBodySize, "response size name");
            AssertEqual("s3lite.client.objects.listed", S3LiteTelemetryNames.ObjectsListed, "objects listed name");
            AssertEqual("s3lite.client.batch_delete.objects", S3LiteTelemetryNames.BatchDeleteObjects, "batch delete objects name");
            AssertEqual("s3lite.client.batch_delete.size", S3LiteTelemetryNames.BatchDeleteSize, "batch delete size name");
            AssertEqual("s3lite.build.info", S3LiteTelemetryNames.BuildInfo, "build info name");
            AssertEqual("s3lite.client.multipart.parts", S3LiteTelemetryNames.MultipartParts, "multipart parts name");
            AssertEqual("s3lite.client.multipart.part.size", S3LiteTelemetryNames.MultipartPartSize, "multipart part size name");
            AssertEqual("aws.s3.upload_id", S3LiteTelemetryNames.AttributeUploadId, "upload ID attribute");
            AssertEqual("aws.s3.part_number", S3LiteTelemetryNames.AttributePartNumber, "part number attribute");
            return Task.CompletedTask;
        }

        internal static Task TestTelemetryDefaultSettingsAsync(CancellationToken cancellationToken)
        {
            S3Client client = new S3Client();
            AssertNotNull(client.Telemetry, "default telemetry settings");
            AssertTrue(client.Telemetry.Enable, "Enable should default to true.");
            AssertTrue(client.Telemetry.EnableMetrics, "EnableMetrics should default to true.");
            AssertTrue(client.Telemetry.EnableTraces, "EnableTraces should default to true.");
            AssertTrue(client.Telemetry.PropagateContext, "PropagateContext should default to true.");
            AssertFalse(client.Telemetry.IncludeObjectKeys, "IncludeObjectKeys should default to false.");
            AssertThrows<ArgumentNullException>(() => client.Telemetry = null!);
            AssertThrows<ArgumentNullException>(() => client.WithTelemetry(null!));

            TelemetrySettings custom = new TelemetrySettings { IncludeObjectKeys = true };
            AssertSame(custom, client.WithTelemetry(custom).Telemetry, "assigned telemetry settings");
            return Task.CompletedTask;
        }

        internal static async Task TestTelemetryNoListenerDoesNotThrowAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                string key = GenerateObjectKey();
                await client.Object.WriteAsync(SyntheticBucketName, key, GetBytes("x"), "text/plain", token: ct).ConfigureAwait(false);
                AssertTrue(await client.Object.ExistsAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false), "object should exist");
                await AssertThrowsAsync<WebException>(() => client.Object.GetAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct)).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryDisabledEmitsNothingAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                client.Telemetry.Enable = false;

                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    await WithoutRuntimePropagationAsync(async () =>
                    {
                        await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                        AssertNull(server.LastRequestHeaders?["traceparent"], "traceparent header when disabled");
                    }).ConfigureAwait(false);

                    await AssertThrowsAsync<WebException>(() => client.Object.GetAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct)).ConfigureAwait(false);

                    AssertEqual(0, capture.Activities.Count, "captured spans");
                    AssertEqual(0, capture.Measurements.Count, "captured measurements");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryContextPropagationAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                // The runtime HttpClient propagator is suppressed so these assertions observe only S3Lite's own injection.
                await WithoutRuntimePropagationAsync(async () =>
                {
                    using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                    {
                        await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);

                        string? traceparent = server.LastRequestHeaders?["traceparent"];
                        AssertNotNull(traceparent, "traceparent header");
                        Activity sendSpan = capture.Spans("stage:send").Single();
                        AssertEqual("00-" + capture.TraceId.ToString() + "-" + sendSpan.SpanId.ToString() + "-01", traceparent, "traceparent value (caller trace, send stage parent)");

                        string? authorization = server.LastRequestHeaders?["Authorization"];
                        AssertNotNull(authorization, "authorization header");
                        AssertFalse(authorization!.Contains("traceparent"), "traceparent must not be a signed header");

                        client.Telemetry.PropagateContext = false;
                        await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                        AssertNull(server.LastRequestHeaders?["traceparent"], "traceparent when PropagateContext is false");
                        client.Telemetry.PropagateContext = true;
                    }

                    // With no S3Lite listener, the caller's ambient activity is still propagated.
                    using (Activity ambient = new Activity("ambient").SetIdFormat(ActivityIdFormat.W3C).Start())
                    {
                        await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                        AssertEqual(ambient.Id, server.LastRequestHeaders?["traceparent"], "ambient traceparent");
                    }
                }).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task WithoutRuntimePropagationAsync(Func<Task> action)
        {
            DistributedContextPropagator original = DistributedContextPropagator.Current;
            DistributedContextPropagator.Current = DistributedContextPropagator.CreateNoOutputPropagator();
            try
            {
                await action().ConfigureAwait(false);
            }
            finally
            {
                DistributedContextPropagator.Current = original;
            }
        }

        internal static async Task TestTelemetryObjectKeysOptInAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                    Activity span = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationGetObject).Single();
                    AssertNull(span.GetTagItem(S3LiteTelemetryNames.AttributeKey), "aws.s3.key when IncludeObjectKeys is false");
                }

                client.Telemetry.IncludeObjectKeys = true;

                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                    await AssertThrowsAsync<WebException>(() => client.Object.GetAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct)).ConfigureAwait(false);

                    Activity ok = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationGetObject).First(a => a.Status == ActivityStatusCode.Ok);
                    AssertEqual(SyntheticHelloKey, ok.GetTagItem(S3LiteTelemetryNames.AttributeKey) as string, "aws.s3.key when IncludeObjectKeys is true");

                    Activity failed = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationGetObject).First(a => a.Status == ActivityStatusCode.Error);
                    AssertTrue(failed.Events.Single(e => e.Name == "exception").Tags.Any(t => t.Key == "exception.message"), "exception.message when IncludeObjectKeys is true");

                    AssertFalse(capture.Measurements.Any(m => m.Tags.ContainsKey(S3LiteTelemetryNames.AttributeKey)), "keys must never be metric labels");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryTogglesAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                client.Telemetry.EnableTraces = false;
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                    AssertEqual(0, capture.Activities.Count, "spans with traces disabled");
                    AssertEqual(1, capture.For(S3LiteTelemetryNames.Operations).Count, "operations with traces disabled");
                    AssertTrue(capture.For(S3LiteTelemetryNames.StageDuration).Count >= 2, "stage metrics with traces disabled");
                }

                client.Telemetry.EnableTraces = true;
                client.Telemetry.EnableMetrics = false;
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                    AssertEqual(1, capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationGetObject).Count, "spans with metrics disabled");
                    AssertEqual(0, capture.Measurements.Count, "measurements with metrics disabled");
                }

                client.Telemetry.EnableMetrics = true;
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture(listenToTraces: false, listenToMetrics: true))
                {
                    await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                    AssertEqual(0, capture.Activities.Count, "spans with no trace listener");
                    AssertEqual(1, capture.For(S3LiteTelemetryNames.Operations).Count, "operations with no trace listener");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryBuildInfoAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    await client.Object.GetAsync(SyntheticBucketName, SyntheticHelloKey, token: ct).ConfigureAwait(false);
                    capture.RecordObservableInstruments();

                    S3LiteCapturedMeasurement info = capture.For(S3LiteTelemetryNames.BuildInfo).Single();
                    AssertEqual(1, (int)info.Value, "build info value");
                    string expectedVersion = typeof(S3Client).Assembly.GetName().Version!.ToString(3);
                    AssertEqual(expectedVersion, info.Tag(S3LiteTelemetryNames.AttributeVersion), "build info version");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestTelemetryLabelsAreBoundedAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    string key = GenerateObjectKey();
                    await client.Object.WriteAsync(SyntheticBucketName, key, GetBytes("x"), token: ct).ConfigureAwait(false);
                    await client.Object.GetAsync(SyntheticBucketName, key, token: ct).ConfigureAwait(false);
                    await AssertThrowsAsync<WebException>(() => client.Object.GetAsync(SyntheticBucketName, SyntheticMissingObjectKey, token: ct)).ConfigureAwait(false);
                    await client.Object.DeleteMultipleAsync(SyntheticBucketName, new[] { key, SyntheticMissingObjectKey }, token: ct).ConfigureAwait(false);

                    HashSet<string> allowed = new HashSet<string>
                    {
                        S3LiteTelemetryNames.AttributeOperation,
                        S3LiteTelemetryNames.AttributeOutcome,
                        S3LiteTelemetryNames.AttributeErrorType,
                        S3LiteTelemetryNames.AttributeStage,
                        S3LiteTelemetryNames.AttributeServerAddress,
                        S3LiteTelemetryNames.AttributeServerPort,
                        S3LiteTelemetryNames.AttributeVersion
                    };

                    AssertTrue(capture.Measurements.Count > 0, "measurements captured");
                    foreach (S3LiteCapturedMeasurement m in capture.Measurements)
                    {
                        foreach (string tagKey in m.Tags.Keys)
                        {
                            AssertTrue(allowed.Contains(tagKey), "Unexpected metric label '" + tagKey + "' on " + m.Name + ".");
                        }

                        foreach (object? value in m.Tags.Values)
                        {
                            string text = Convert.ToString(value) ?? String.Empty;
                            AssertFalse(text.Contains(key) || text.Contains(SyntheticBucketName), "Metric label on " + m.Name + " carries a bucket or key.");
                        }
                    }
                }
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
