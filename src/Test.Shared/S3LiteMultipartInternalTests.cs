namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using static Test.Shared.S3LiteAssert;

    /// <summary>
    /// Internal surface tests for multipart: part planning, query encoding, XML documents, and error detection.
    /// </summary>
    internal static class S3LiteMultipartInternalTests
    {
        private const long _MiB = 1024 * 1024;

        internal static Task TestPartPlanningAsync()
        {
            MultipartUploadOptions options = new MultipartUploadOptions();

            AssertEqual(8 * _MiB, MultipartUploader.PlanPartSize(100 * _MiB, options), "default part size");
            AssertEqual(13, MultipartUploader.CountParts(100 * _MiB, 8 * _MiB), "part count with a remainder");
            AssertEqual(2, MultipartUploader.CountParts(16 * _MiB, 8 * _MiB), "part count for an exact multiple");

            // 100 GiB in 10,000 parts needs 10,737,419 bytes per part, rounded up to 11 MiB.
            AssertEqual(11 * _MiB, MultipartUploader.PlanPartSize(100L * 1024 * _MiB, options), "grown part size");

            // A configured size above the minimum that is not a whole MiB is kept as is.
            options.PartSize = 6 * _MiB + 1;
            AssertEqual(6 * _MiB + 1, MultipartUploader.PlanPartSize(10 * _MiB, options), "configured part size kept");

            // Exactly the limit is accepted; one byte more is not.
            options.PartSize = 8 * _MiB;
            long limit = 10000L * MultipartUploadOptions.MaximumPartSize;
            AssertEqual(MultipartUploadOptions.MaximumPartSize, MultipartUploader.PlanPartSize(limit, options), "part size at the 5 GiB x 10,000 limit");
            AssertThrows<ArgumentOutOfRangeException>(() => MultipartUploader.PlanPartSize(limit + 1, options));

            options.MinimumPartSize = 9 * _MiB;
            AssertThrows<ArgumentOutOfRangeException>(() => MultipartUploader.PlanPartSize(100 * _MiB, options));
            return Task.CompletedTask;
        }

        internal static Task TestQueryEncodingAsync()
        {
            S3Client client = new S3Client()
                .WithHostname("localhost")
                .WithPort(9000)
                .WithProtocol(ProtocolEnum.Http)
                .WithRequestStyle(RequestStyleEnum.PathStyle);

            string flag = client.Urls.BuildWithQuery("bucket", "key", new S3QueryString().AddFlag("uploads"));
            AssertEqual("http://localhost:9000/bucket/key?uploads", flag, "value-less flag");

            string part = client.Urls.BuildWithQuery("bucket", "key", new S3QueryString().Add("partNumber", "3").Add("uploadId", "a+b/c=d e~"));
            AssertEqual("http://localhost:9000/bucket/key?partNumber=3&uploadId=a%2Bb%2Fc%3Dd%20e~", part, "encoded upload ID");

            string skipped = client.Urls.BuildWithQuery("bucket", null, new S3QueryString().AddFlag("uploads").Add("prefix", null).Add("max-uploads", "5"));
            AssertEqual("http://localhost:9000/bucket/?uploads&max-uploads=5", skipped, "null values omitted");

            string versioned = client.Urls.Build("bucket", "key", "v+1/2=");
            AssertEqual("http://localhost:9000/bucket/key?versionId=v%2B1%2F2%3D", versioned, "encoded versionId");

            string utf8 = client.Urls.BuildWithQuery("bucket", null, new S3QueryString().Add("prefix", "café/"));
            AssertEqual("http://localhost:9000/bucket/?prefix=caf%C3%A9%2F", utf8, "UTF-8 percent-encoding");
            return Task.CompletedTask;
        }

        internal static Task TestXmlDocumentsAsync()
        {
            SerializationHelper serializer = new SerializationHelper();

            CompleteMultipartUpload request = new CompleteMultipartUpload(new List<CompletedPart>
            {
                new CompletedPart(1, "\"aaa\""),
                new CompletedPart(2, "\"bbb\"")
            });
            string xml = serializer.SerializeXml(request);
            AssertTrue(xml.Contains("<CompleteMultipartUpload"), "root element: " + xml);
            AssertTrue(xml.Contains("<Part><PartNumber>1</PartNumber><ETag>\"aaa\"</ETag></Part>"), "part element: " + xml);
            AssertFalse(xml.Contains("Size"), "Size must not be serialized.");
            CompleteMultipartUpload roundTrip = serializer.DeserializeXml<CompleteMultipartUpload>(xml);
            AssertEqual(2, roundTrip.Parts.Count, "round-trip part count");
            AssertEqual("\"bbb\"", roundTrip.Parts[1].ETag, "round-trip ETag");

            string initiate = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><InitiateMultipartUploadResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\">"
                + "<Bucket>b</Bucket><Key>k</Key><UploadId>VXBsb2Fk</UploadId></InitiateMultipartUploadResult>";
            AssertEqual("VXBsb2Fk", serializer.DeserializeXml<InitiateMultipartUploadResult>(initiate).UploadId, "initiate upload ID");

            string complete = "<CompleteMultipartUploadResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><Location>http://b.s3/k</Location>"
                + "<Bucket>b</Bucket><Key>k</Key><ETag>\"3858f62230ac3c915f300c664312c11f-9\"</ETag></CompleteMultipartUploadResult>";
            AssertEqual("\"3858f62230ac3c915f300c664312c11f-9\"", serializer.DeserializeXml<CompleteMultipartUploadResult>(complete).ETag, "complete ETag");

            string parts = "<ListPartsResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><Bucket>b</Bucket><Key>k</Key><UploadId>u</UploadId>"
                + "<PartNumberMarker>1</PartNumberMarker><NextPartNumberMarker>3</NextPartNumberMarker><MaxParts>2</MaxParts><IsTruncated>true</IsTruncated>"
                + "<Part><PartNumber>2</PartNumber><LastModified>2026-01-02T03:04:05.000Z</LastModified><ETag>\"x\"</ETag><Size>5242880</Size></Part>"
                + "<Part><PartNumber>3</PartNumber><LastModified>2026-01-02T03:04:06.000Z</LastModified><ETag>\"y\"</ETag><Size>10</Size></Part>"
                + "<Initiator><ID>i</ID><DisplayName>n</DisplayName></Initiator><Owner><ID>o</ID></Owner><StorageClass>STANDARD</StorageClass></ListPartsResult>";
            ListPartsResult listed = serializer.DeserializeXml<ListPartsResult>(parts);
            AssertEqual(2, listed.Parts.Count, "listed parts");
            AssertEqual(3, listed.NextPartNumberMarker, "next part number marker");
            AssertTrue(listed.IsTruncated, "IsTruncated");
            AssertEqual(5242880L, listed.Parts[0].Size, "part size");
            AssertEqual("i", listed.Initiator?.ID, "initiator");

            string uploads = "<ListMultipartUploadsResult xmlns=\"http://s3.amazonaws.com/doc/2006-03-01/\"><Bucket>b</Bucket><KeyMarker></KeyMarker>"
                + "<UploadIdMarker></UploadIdMarker><NextKeyMarker>k2</NextKeyMarker><NextUploadIdMarker>u2</NextUploadIdMarker><MaxUploads>2</MaxUploads>"
                + "<IsTruncated>true</IsTruncated><Upload><Key>k1</Key><UploadId>u1</UploadId><Initiated>2026-01-02T03:04:05.000Z</Initiated></Upload>"
                + "<Upload><Key>k2</Key><UploadId>u2</UploadId><StorageClass>STANDARD</StorageClass><Initiated>2026-01-02T03:04:05.000Z</Initiated></Upload></ListMultipartUploadsResult>";
            ListMultipartUploadsResult listedUploads = serializer.DeserializeXml<ListMultipartUploadsResult>(uploads);
            AssertEqual(2, listedUploads.Uploads.Count, "listed uploads");
            AssertEqual("u2", listedUploads.NextUploadIdMarker, "next upload ID marker");
            AssertEqual("k1", listedUploads.Uploads[0].Key, "first upload key");
            return Task.CompletedTask;
        }

        internal static Task TestErrorDocumentDetectionAsync()
        {
            AssertTrue(S3ErrorBuilder.IsErrorDocument("<?xml version=\"1.0\"?>\n<Error><Code>InternalError</Code><Message>m</Message></Error>"), "error document");
            AssertTrue(S3ErrorBuilder.IsErrorDocument("  \n<Error xmlns=\"x\"><Code>SlowDown</Code></Error>"), "error document with leading whitespace");
            AssertFalse(S3ErrorBuilder.IsErrorDocument("<CompleteMultipartUploadResult><ETag>\"e\"</ETag></CompleteMultipartUploadResult>"), "success document");
            AssertFalse(S3ErrorBuilder.IsErrorDocument(""), "empty body");
            AssertFalse(S3ErrorBuilder.IsErrorDocument(null), "null body");
            AssertFalse(S3ErrorBuilder.IsErrorDocument("not xml"), "non-XML body");
            return Task.CompletedTask;
        }

        internal static Task TestHeaderCopyAsync()
        {
            NameValueCollection caller = new NameValueCollection();
            caller.Add("x-amz-meta-a", "1");
            caller.Add("x-amz-meta-a", "2");

            NameValueCollection copy = S3RequestExecutor.CopyHeaders(caller);
            copy.Add("x-amz-date", "20260101T000000Z");

            AssertEqual(1, caller.Count, "caller collection count");
            AssertNull(caller["x-amz-date"], "caller collection must not gain headers");
            AssertEqual("1,2", copy["x-amz-meta-a"], "repeated values copied");
            AssertEqual(0, S3RequestExecutor.CopyHeaders(null).Count, "null copies to an empty collection");
            return Task.CompletedTask;
        }
    }
}
