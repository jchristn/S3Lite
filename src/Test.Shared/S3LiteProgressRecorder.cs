namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using S3Lite;

    /// <summary>
    /// Synchronous progress sink that records every report (unlike Progress&lt;T&gt;, which posts asynchronously).
    /// Thread safe.
    /// </summary>
    internal sealed class S3LiteProgressRecorder : IProgress<MultipartUploadProgress>
    {
        private readonly List<MultipartUploadProgress> _Reports = new List<MultipartUploadProgress>();
        private readonly object _Lock = new object();
        private readonly Action<MultipartUploadProgress>? _OnReport;

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="onReport">Optional callback invoked for each report, after it is recorded.</param>
        internal S3LiteProgressRecorder(Action<MultipartUploadProgress>? onReport = null)
        {
            _OnReport = onReport;
        }

        /// <summary>
        /// Snapshot of the reports received so far, in arrival order.
        /// </summary>
        internal List<MultipartUploadProgress> Reports
        {
            get
            {
                lock (_Lock) return new List<MultipartUploadProgress>(_Reports);
            }
        }

        /// <summary>
        /// Record a report.
        /// </summary>
        /// <param name="value">Report.</param>
        public void Report(MultipartUploadProgress value)
        {
            lock (_Lock) _Reports.Add(value);
            _OnReport?.Invoke(value);
        }
    }
}
