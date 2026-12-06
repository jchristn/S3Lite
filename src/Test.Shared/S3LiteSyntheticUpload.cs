namespace Test.Shared
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// An in-progress synthetic multipart upload.  Guarded by the owning <see cref="S3LiteSyntheticMultipartStore"/> lock.
    /// </summary>
    internal sealed class S3LiteSyntheticUpload
    {
        /// <summary>
        /// Upload ID.
        /// </summary>
        internal string UploadId { get; }

        /// <summary>
        /// Bucket name.
        /// </summary>
        internal string Bucket { get; }

        /// <summary>
        /// Object key.
        /// </summary>
        internal string Key { get; }

        /// <summary>
        /// Content type supplied at creation.
        /// </summary>
        internal string ContentType { get; }

        /// <summary>
        /// Directory holding the part files.
        /// </summary>
        internal string Directory { get; }

        /// <summary>
        /// Creation timestamp.
        /// </summary>
        internal DateTime InitiatedUtc { get; } = DateTime.UtcNow;

        /// <summary>
        /// Parts by part number.  A re-uploaded part number replaces the earlier part.
        /// </summary>
        internal SortedDictionary<int, S3LiteSyntheticPart> Parts { get; } = new SortedDictionary<int, S3LiteSyntheticPart>();

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="uploadId">Upload ID.</param>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="contentType">Content type.</param>
        /// <param name="directory">Part directory.</param>
        internal S3LiteSyntheticUpload(string uploadId, string bucket, string key, string contentType, string directory)
        {
            UploadId = uploadId;
            Bucket = bucket;
            Key = key;
            ContentType = contentType;
            Directory = directory;
        }
    }
}
