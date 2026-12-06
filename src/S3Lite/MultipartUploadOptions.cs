namespace S3Lite
{
    using System;

    /// <summary>
    /// Settings for <see cref="MultipartApis.UploadAsync"/>, <see cref="MultipartApis.UploadFileAsync"/>, and
    /// <see cref="MultipartApis.UploadFromFactoryAsync"/>.
    /// Not thread safe for modification; do not change an instance while an upload that uses it is running.
    /// One instance may be shared by uploads that do not modify it.
    /// </summary>
    public class MultipartUploadOptions
    {
        #region Public-Members

        /// <summary>
        /// Largest part size S3 accepts: 5 GiB.
        /// </summary>
        public const long MaximumPartSize = 5L * 1024 * 1024 * 1024;

        /// <summary>
        /// Objects at or below this size are uploaded with a single PUT; larger objects use multipart.  Default is 16 MiB (16777216).  Minimum is 0 (always multipart for non-empty objects), maximum is 5 GiB.  Empty objects always use a single PUT.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set below 0 or above 5 GiB.</exception>
        public long MultipartThreshold
        {
            get
            {
                return _MultipartThreshold;
            }
            set
            {
                if (value < 0 || value > MaximumPartSize) throw new ArgumentOutOfRangeException(nameof(MultipartThreshold), "MultipartThreshold must be at least 0 and at most 5 GiB.");
                _MultipartThreshold = value;
            }
        }

        /// <summary>
        /// Size of each part except the last.  Default is 8 MiB (8388608).  Minimum is 1, maximum is 5 GiB, and it must be at least <see cref="MinimumPartSize"/> when an upload starts.  Increased automatically (rounded up to a whole MiB) when the object would otherwise need more than <see cref="MaximumPartCount"/> parts.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set below 1 or above 5 GiB.</exception>
        public long PartSize
        {
            get
            {
                return _PartSize;
            }
            set
            {
                if (value < 1 || value > MaximumPartSize) throw new ArgumentOutOfRangeException(nameof(PartSize), "PartSize must be at least 1 and at most 5 GiB.");
                _PartSize = value;
            }
        }

        /// <summary>
        /// Smallest part size the server accepts for every part except the last.  Default is 5 MiB (5242880), the S3 minimum.  Minimum is 1, maximum is 5 GiB.  Lower it only for servers that allow smaller parts.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set below 1 or above 5 GiB.</exception>
        public long MinimumPartSize
        {
            get
            {
                return _MinimumPartSize;
            }
            set
            {
                if (value < 1 || value > MaximumPartSize) throw new ArgumentOutOfRangeException(nameof(MinimumPartSize), "MinimumPartSize must be at least 1 and at most 5 GiB.");
                _MinimumPartSize = value;
            }
        }

        /// <summary>
        /// Largest number of parts in one upload.  Default is 10000, the S3 maximum.  Minimum is 1, maximum is 10000.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set below 1 or above 10000.</exception>
        public int MaximumPartCount
        {
            get
            {
                return _MaximumPartCount;
            }
            set
            {
                if (value < 1 || value > 10000) throw new ArgumentOutOfRangeException(nameof(MaximumPartCount), "MaximumPartCount must be at least 1 and at most 10000.");
                _MaximumPartCount = value;
            }
        }

        /// <summary>
        /// Parts uploaded at the same time.  Default is 1 (one part at a time).  Minimum is 1, maximum is 64.  Values above 1 are only valid for <see cref="MultipartApis.UploadFileAsync"/> and <see cref="MultipartApis.UploadFromFactoryAsync"/>, because each concurrent part needs its own stream.  Each part in flight holds one HTTP connection; memory use does not grow with this value.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set below 1 or above 64.</exception>
        public int MaxConcurrentParts
        {
            get
            {
                return _MaxConcurrentParts;
            }
            set
            {
                if (value < 1 || value > 64) throw new ArgumentOutOfRangeException(nameof(MaxConcurrentParts), "MaxConcurrentParts must be at least 1 and at most 64.");
                _MaxConcurrentParts = value;
            }
        }

        /// <summary>
        /// Abort the multipart upload when any step fails or is cancelled, so the server discards the uploaded parts.
        /// Default is true.  When false, the upload ID is still added to the exception's Data under "UploadId" so the
        /// caller can resume or abort it.
        /// </summary>
        public bool AbortOnFailure { get; set; } = true;

        /// <summary>
        /// Time allowed for the abort request after a failure.  The abort does not use the caller's cancellation token,
        /// which may already be cancelled.  Default is 30 seconds.  Minimum is 1 second, maximum is 10 minutes.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set below 1 second or above 10 minutes.</exception>
        public TimeSpan AbortTimeout
        {
            get
            {
                return _AbortTimeout;
            }
            set
            {
                if (value < TimeSpan.FromSeconds(1) || value > TimeSpan.FromMinutes(10))
                    throw new ArgumentOutOfRangeException(nameof(AbortTimeout), "AbortTimeout must be between 1 second and 10 minutes.");
                _AbortTimeout = value;
            }
        }

        /// <summary>
        /// Receives a progress snapshot after each part completes, or null.  Default is null.
        /// With concurrent parts, reports can arrive out of part number order; byte and part counts never decrease.
        /// </summary>
        public IProgress<MultipartUploadProgress>? Progress { get; set; } = null;

        #endregion

        #region Private-Members

        private long _MultipartThreshold = 16L * 1024 * 1024;
        private long _PartSize = 8L * 1024 * 1024;
        private long _MinimumPartSize = 5L * 1024 * 1024;
        private int _MaximumPartCount = 10000;
        private int _MaxConcurrentParts = 1;
        private TimeSpan _AbortTimeout = TimeSpan.FromSeconds(30);

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate with the defaults.
        /// </summary>
        public MultipartUploadOptions()
        {

        }

        #endregion
    }
}
