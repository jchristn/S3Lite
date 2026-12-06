namespace S3Lite.ApiObjects
{
    using System;
    using System.Xml.Serialization;

    /// <summary>
    /// Result of a CompleteMultipartUpload request.
    /// </summary>
    [XmlRoot(ElementName = "CompleteMultipartUploadResult", IsNullable = true)]
    public class CompleteMultipartUploadResult
    {
        // Namespace = "http://s3.amazonaws.com/doc/2006-03-01/"

        #region Public-Members

        /// <summary>
        /// URL of the new object.
        /// </summary>
        [XmlElement(ElementName = "Location", IsNullable = true)]
        public string? Location { get; set; } = null;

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
        /// ETag of the new object.  For a multipart object this is not an MD5 of the content; it has the form "&lt;hash&gt;-&lt;part count&gt;".
        /// </summary>
        [XmlElement(ElementName = "ETag", IsNullable = true)]
        public string? ETag { get; set; } = null;

        #endregion

        #region Private-Members

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public CompleteMultipartUploadResult()
        {

        }

        #endregion

        #region Public-Methods

        #endregion

        #region Private-Methods

        #endregion
    }
}
