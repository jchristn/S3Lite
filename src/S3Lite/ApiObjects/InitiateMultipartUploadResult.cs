namespace S3Lite.ApiObjects
{
    using System;
    using System.Xml.Serialization;

    /// <summary>
    /// Result of a CreateMultipartUpload request.
    /// </summary>
    [XmlRoot(ElementName = "InitiateMultipartUploadResult", IsNullable = true)]
    public class InitiateMultipartUploadResult
    {
        // Namespace = "http://s3.amazonaws.com/doc/2006-03-01/"

        #region Public-Members

        /// <summary>
        /// Bucket name.
        /// </summary>
        [XmlElement(ElementName = "Bucket", IsNullable = true)]
        public string? Bucket { get; set; } = null;

        /// <summary>
        /// Object key.
        /// </summary>
        [XmlElement(ElementName = "Key", IsNullable = true)]
        public string? Key { get; set; } = null;

        /// <summary>
        /// Upload ID used by every subsequent call for this upload.
        /// </summary>
        [XmlElement(ElementName = "UploadId", IsNullable = true)]
        public string? UploadId { get; set; } = null;

        #endregion

        #region Private-Members

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public InitiateMultipartUploadResult()
        {

        }

        #endregion

        #region Public-Methods

        #endregion

        #region Private-Methods

        #endregion
    }
}
