namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using Touchstone.Core;
    using static Test.Shared.S3LiteAssert;
    using static Test.Shared.S3LiteMultipartTestHelpers;
    using static Test.Shared.S3LiteSyntheticConstants;
    using static Test.Shared.S3LiteSyntheticHarness;
    using static Test.Shared.S3LiteTestHelpers;

    /// <summary>
    /// Telemetry for multipart uploads: the parent span, child operation spans, and part metrics.
    /// </summary>
    internal static class S3LiteTelemetryMultipartTests
    {
        internal static async Task TestMultipartParentSpanAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    long length = 2L * SmallPartSize + 10;
                    UploadResult result;

                    using (S3LitePatternStream source = new S3LitePatternStream(length))
                    {
                        result = await client.Multipart.UploadAsync(SyntheticBucketName, GenerateObjectKey(), source, length, options: SmallOptions(), token: ct).ConfigureAwait(false);
                    }

                    Activity parent = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationMultipartUpload).Single();
                    AssertEqual(result.UploadId, parent.GetTagItem(S3LiteTelemetryNames.AttributeUploadId) as string, "parent upload ID tag");
                    AssertEqual(3, Convert.ToInt32(parent.GetTagItem(S3LiteTelemetryNames.AttributePartCount)), "parent part count tag");
                    AssertEqual((long)SmallPartSize, Convert.ToInt64(parent.GetTagItem(S3LiteTelemetryNames.AttributePartSize)), "parent part size tag");
                    AssertEqual(length, Convert.ToInt64(parent.GetTagItem(S3LiteTelemetryNames.AttributeObjectSize)), "parent object size tag");
                    AssertTrue(parent.Status != ActivityStatusCode.Error, "Parent span should not be an error.");

                    List<Activity> create = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationCreateMultipartUpload);
                    List<Activity> parts = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationUploadPart);
                    List<Activity> complete = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationCompleteMultipartUpload);
                    AssertEqual(1, create.Count, "create spans");
                    AssertEqual(3, parts.Count, "part spans");
                    AssertEqual(1, complete.Count, "complete spans");

                    foreach (Activity child in create.Concat(parts).Concat(complete))
                    {
                        AssertEqual(parent.TraceId.ToString(), child.TraceId.ToString(), "child trace ID");
                        AssertEqual(parent.SpanId.ToString(), child.ParentSpanId.ToString(), "child parent span ID for " + child.DisplayName);
                    }

                    AssertEqual("1,2,3", String.Join(",", parts.Select(p => Convert.ToInt32(p.GetTagItem(S3LiteTelemetryNames.AttributePartNumber))).OrderBy(n => n)), "part number tags");
                    AssertTrue(parts.All(p => (p.GetTagItem(S3LiteTelemetryNames.AttributeUploadId) as string) == result.UploadId), "Part spans carry the upload ID.");
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestMultipartPartMetricsAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    long length = 3L * SmallPartSize + 5;
                    string key = GenerateObjectKey();
                    UploadResult result;

                    using (S3LitePatternStream source = new S3LitePatternStream(length))
                    {
                        result = await client.Multipart.UploadAsync(SyntheticBucketName, key, source, length, options: SmallOptions(), token: ct).ConfigureAwait(false);
                    }

                    List<S3LiteCapturedMeasurement> counts = capture.For(S3LiteTelemetryNames.MultipartParts);
                    AssertEqual(4, (int)counts.Where(m => m.Tag(S3LiteTelemetryNames.AttributeOutcome) == S3LiteTelemetryNames.OutcomeSuccess).Sum(m => m.Value), "successful part count");
                    AssertEqual("{part}", counts[0].Unit, "part counter unit");

                    List<S3LiteCapturedMeasurement> sizes = capture.For(S3LiteTelemetryNames.MultipartPartSize);
                    AssertEqual(4, sizes.Count, "part size measurements");
                    AssertEqual(length, (long)sizes.Sum(m => m.Value), "sum of part sizes");
                    AssertEqual("By", sizes[0].Unit, "part size unit");

                    foreach (S3LiteCapturedMeasurement m in counts.Concat(sizes))
                    {
                        foreach (string tagKey in m.Tags.Keys)
                            AssertEqual(S3LiteTelemetryNames.AttributeOutcome, tagKey, "only the outcome label is allowed on " + m.Name);
                    }

                    foreach (S3LiteCapturedMeasurement m in capture.Measurements)
                    {
                        foreach (object? value in m.Tags.Values)
                        {
                            string text = Convert.ToString(value) ?? String.Empty;
                            AssertFalse(text.Contains(key) || (result.UploadId != null && text.Contains(result.UploadId)), "Metric label on " + m.Name + " carries a key or upload ID.");
                        }
                    }
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        internal static async Task TestMultipartFailureRecordedAsync(CancellationToken cancellationToken)
        {
            await ExecuteWithSyntheticClientAsync(RequestTransportMode.Internal, true, async (server, httpClient, client, ct) =>
            {
                using (S3LiteTelemetryCapture capture = new S3LiteTelemetryCapture())
                {
                    long length = 3L * SmallPartSize;
                    server.Multipart.FailPartNumber = 2;

                    using (S3LitePatternStream source = new S3LitePatternStream(length))
                    {
                        await AssertThrowsAsync<WebException>(
                            () => client.Multipart.UploadAsync(SyntheticBucketName, GenerateObjectKey(), source, length, options: SmallOptions(), token: ct)).ConfigureAwait(false);
                    }

                    List<S3LiteCapturedMeasurement> counts = capture.For(S3LiteTelemetryNames.MultipartParts);
                    AssertEqual(1, (int)counts.Where(m => m.Tag(S3LiteTelemetryNames.AttributeOutcome) == S3LiteTelemetryNames.OutcomeSuccess).Sum(m => m.Value), "successful parts");
                    AssertEqual(1, (int)counts.Where(m => m.Tag(S3LiteTelemetryNames.AttributeOutcome) == S3LiteTelemetryNames.OutcomeError).Sum(m => m.Value), "failed parts");

                    Activity parent = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationMultipartUpload).Single();
                    AssertTrue(parent.Status == ActivityStatusCode.Error, "Parent span should be an error.");
                    AssertEqual(true, (bool)parent.GetTagItem(S3LiteTelemetryNames.AttributeAborted)!, "parent aborted tag");

                    Activity abort = capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationAbortMultipartUpload).Single();
                    AssertEqual(parent.SpanId.ToString(), abort.ParentSpanId.ToString(), "abort span parent");
                    AssertTrue(capture.Spans(S3LiteTelemetryNames.OperationSpanPrefix + S3LiteTelemetryNames.OperationCompleteMultipartUpload).Count == 0, "No complete span after a failed part.");
                }
            }, cancellationToken).ConfigureAwait(false);
        }
    }
}
