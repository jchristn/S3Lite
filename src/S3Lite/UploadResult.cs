namespace S3Lite
{
    using System;

    /// <summary>
    /// Result of <see cref="MultipartApis.UploadAsync"/>, <see cref="MultipartApis.UploadFileAsync"/>, or
    /// <see cref="MultipartApis.UploadFromFactoryAsync"/>.
    /// </summary>
    public class UploadResult
    {
        #region Public-Members

        /// <summary>
        /// Bucket.
        /// </summary>
        public string Bucket { get; set; } = "";

        /// <summary>
        /// Key.
        /// </summary>
        public string Key { get; set; } = "";

        /// <summary>
        /// ETag of the new object, or null if the server did not return one.  For a multipart upload this is not an
        /// MD5 of the content; it has the form "&lt;hash&gt;-&lt;part count&gt;".
        /// </summary>
        public string? ETag { get; set; } = null;

        /// <summary>
        /// Object size in bytes.
        /// </summary>
        public long Size { get; set; } = 0;

        /// <summary>
        /// True when the object was uploaded with multipart, false for a single PUT.
        /// </summary>
        public bool IsMultipart { get; set; } = false;

        /// <summary>
        /// Upload ID, or null for a single PUT.
        /// </summary>
        public string? UploadId { get; set; } = null;

        /// <summary>
        /// Number of parts.  1 for a single PUT.
        /// </summary>
        public int PartCount { get; set; } = 1;

        /// <summary>
        /// Size of each part except the last.  Equal to <see cref="Size"/> for a single PUT.
        /// </summary>
        public long PartSize { get; set; } = 0;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public UploadResult()
        {

        }

        #endregion
    }
}
