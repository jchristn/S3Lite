namespace S3Lite.ApiObjects
{
    using System;
    using System.Xml.Serialization;

    /// <summary>
    /// An in-progress multipart upload listed by ListMultipartUploads.
    /// </summary>
    [XmlRoot(ElementName = "Upload", IsNullable = true)]
    public class MultipartUpload
    {
        // Namespace = "http://s3.amazonaws.com/doc/2006-03-01/"

        #region Public-Members

        /// <summary>
        /// Object key.
        /// </summary>
        [XmlElement(ElementName = "Key", IsNullable = true)]
        public string? Key { get; set; } = null;

        /// <summary>
        /// Upload ID.
        /// </summary>
        [XmlElement(ElementName = "UploadId", IsNullable = true)]
        public string? UploadId { get; set; } = null;

        /// <summary>
        /// Identity that started the upload.
        /// </summary>
        [XmlElement(ElementName = "Initiator", IsNullable = true)]
        public Owner? Initiator { get; set; } = null;

        /// <summary>
        /// Owner of the object being uploaded.
        /// </summary>
        [XmlElement(ElementName = "Owner", IsNullable = true)]
        public Owner? Owner { get; set; } = null;

        /// <summary>
        /// Storage class of the object being uploaded.
        /// </summary>
        [XmlElement(ElementName = "StorageClass", IsNullable = true)]
        public string? StorageClass { get; set; } = null;

        /// <summary>
        /// Timestamp when the upload was started.
        /// </summary>
        [XmlElement(ElementName = "Initiated")]
        public DateTime Initiated { get; set; } = DateTime.UtcNow;

        #endregion

        #region Private-Members

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public MultipartUpload()
        {

        }

        #endregion

        #region Public-Methods

        #endregion

        #region Private-Methods

        #endregion
    }
}
