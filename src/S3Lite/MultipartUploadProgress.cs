namespace S3Lite
{
    using System;

    /// <summary>
    /// Snapshot of a multipart upload's progress, reported after each part completes.  Immutable and thread safe.
    /// </summary>
    public class MultipartUploadProgress
    {
        #region Public-Members

        /// <summary>
        /// Upload ID.
        /// </summary>
        public string UploadId { get; }

        /// <summary>
        /// Bytes uploaded so far, across all completed parts.
        /// </summary>
        public long BytesUploaded { get; }

        /// <summary>
        /// Total bytes in the object.
        /// </summary>
        public long TotalBytes { get; }

        /// <summary>
        /// Parts completed so far.
        /// </summary>
        public int PartsCompleted { get; }

        /// <summary>
        /// Total parts in the upload.
        /// </summary>
        public int TotalParts { get; }

        /// <summary>
        /// Part number of the part that just completed.
        /// </summary>
        public int PartNumber { get; }

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="uploadId">Upload ID.</param>
        /// <param name="bytesUploaded">Bytes uploaded so far.</param>
        /// <param name="totalBytes">Total bytes.</param>
        /// <param name="partsCompleted">Parts completed so far.</param>
        /// <param name="totalParts">Total parts.</param>
        /// <param name="partNumber">Part number that just completed.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="uploadId"/> is null.</exception>
        public MultipartUploadProgress(string uploadId, long bytesUploaded, long totalBytes, int partsCompleted, int totalParts, int partNumber)
        {
            UploadId = uploadId ?? throw new ArgumentNullException(nameof(uploadId));
            BytesUploaded = bytesUploaded;
            TotalBytes = totalBytes;
            PartsCompleted = partsCompleted;
            TotalParts = totalParts;
            PartNumber = partNumber;
        }

        #endregion
    }
}
