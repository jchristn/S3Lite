namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;
    using static Test.Shared.S3LiteConnectivityTests;
    using static Test.Shared.S3LiteGuardTests;
    using static Test.Shared.S3LiteInternalSurfaceTests;
    using static Test.Shared.S3LiteMultipartLiveTests;
    using static Test.Shared.S3LiteMultipartSuites;
    using static Test.Shared.S3LiteObjectLifecycleTests;
    using static Test.Shared.S3LiteStreamingSuites;
    using static Test.Shared.S3LiteSyntheticSuites;
    using static Test.Shared.S3LiteTelemetryTests;

    /// <summary>
    /// Shared Touchstone test suites for S3Lite.
    /// </summary>
    public static class S3LiteTestSuites
    {
        /// <summary>
        /// All S3Lite test suites created from the current active settings.
        /// </summary>
        public static IReadOnlyList<TestSuiteDescriptor> All
        {
            get
            {
                S3LiteTestSettings settings = S3LiteTestSettings.Current;

                return new List<TestSuiteDescriptor>
                {
                    BuildGuardSuite(),
                    BuildInternalSurfaceSuite(),
                    BuildSyntheticAnonymousSuite(RequestTransportMode.Internal),
                    BuildSyntheticAnonymousSuite(RequestTransportMode.External),
                    BuildSyntheticAuthenticatedSuite(RequestTransportMode.Internal),
                    BuildSyntheticAuthenticatedSuite(RequestTransportMode.External),
                    BuildSyntheticStreamingSuite(RequestTransportMode.Internal),
                    BuildSyntheticStreamingSuite(RequestTransportMode.External),
                    BuildMultipartGuardSuite(),
                    BuildMultipartInternalSuite(),
                    BuildSyntheticMultipartSuite(RequestTransportMode.Internal),
                    BuildSyntheticMultipartSuite(RequestTransportMode.External),
                    BuildSyntheticChunkedResponseSuite(RequestTransportMode.Internal),
                    BuildSyntheticChunkedResponseSuite(RequestTransportMode.External),
                    BuildSyntheticAnonymousSuite(RequestTransportMode.Internal, chunked: true),
                    BuildSyntheticAnonymousSuite(RequestTransportMode.External, chunked: true),
                    BuildSyntheticAuthenticatedSuite(RequestTransportMode.Internal, chunked: true),
                    BuildSyntheticAuthenticatedSuite(RequestTransportMode.External, chunked: true),
                    BuildSyntheticStreamingSuite(RequestTransportMode.Internal, chunked: true),
                    BuildSyntheticStreamingSuite(RequestTransportMode.External, chunked: true),
                    BuildSyntheticMultipartSuite(RequestTransportMode.Internal, chunked: true),
                    BuildSyntheticMultipartSuite(RequestTransportMode.External, chunked: true),
                    BuildSyntheticMultipartLargeSuite(RequestTransportMode.Internal),
                    BuildSyntheticMultipartLargeSuite(RequestTransportMode.External),
                    BuildTelemetrySuite(),
                    BuildConnectivitySuite(settings),
                    BuildObjectLifecycleSuite(settings),
                    BuildMultipartLifecycleSuite(settings)
                };
            }
        }
    }
}
