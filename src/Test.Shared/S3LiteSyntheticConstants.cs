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
    using AWSSignatureGenerator;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;

    /// <summary>
    /// Fixture names and sizes shared by the synthetic test suites.
    /// </summary>
    internal static class S3LiteSyntheticConstants
    {
        internal const string SyntheticSinkBucketName = "synthetic-sink";

        internal const string SyntheticGeneratedKey = "generated/large.bin";

        internal const long LargeStreamLength = 64L * 1024 * 1024;

        internal const long SmallGeneratedLength = 300000;

        internal const string SyntheticSmallGeneratedKey = "generated/small.bin";

        internal const string SyntheticBucketName = "synthetic-bucket";

        internal const string SyntheticFolderKeyOne = "folder/one.txt";

        internal const string SyntheticFolderKeyTwo = "folder/two.txt";

        internal const string SyntheticHelloContent = "Hello from the synthetic S3 server.";

        internal const string SyntheticHelloKey = "hello.txt";

        internal const string SyntheticMissingBucketName = "missing-bucket";

        internal const string SyntheticMissingObjectKey = "missing.txt";

        internal const string SyntheticOtherKey = "other/three.txt";

        internal const string GatewayAccessKey = "synthetic-access-key";

        internal const string GatewaySecretKey = "synthetic-secret-key";

        internal const string GatewayUpstreamHostname = "s3.upstream.example";
    }
}
