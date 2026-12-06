namespace Test.Automated
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Host options parsed from the command line that are not part of <see cref="Test.Shared.S3LiteTestSettings"/>.
    /// </summary>
    internal sealed class AutomatedOptions
    {
        /// <summary>
        /// Path for Touchstone JSON results, or null.  With --docker, the server name is added before the extension.
        /// </summary>
        internal string? ResultsPath { get; set; } = null;

        /// <summary>
        /// Docker targets to validate against (minio, less3), in order.  Empty when --docker was not supplied.
        /// </summary>
        internal List<string> DockerTargets { get; } = new List<string>();

        /// <summary>
        /// MinIO image override, or null for the default.
        /// </summary>
        internal string? MinioImage { get; set; } = null;

        /// <summary>
        /// Less3 image override, or null for the default.
        /// </summary>
        internal string? Less3Image { get; set; } = null;
    }
}
