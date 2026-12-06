namespace S3Lite.ApiObjects
{
    using System;
    using System.Collections.Generic;
    using System.Xml.Serialization;

    /// <summary>
    /// Result of a ListMultipartUploads request.  When <see cref="IsTruncated"/> is true, pass <see cref="NextKeyMarker"/>
    /// and <see cref="NextUploadIdMarker"/> as the markers to list the next page.
    /// </summary>
    [XmlRoot(ElementName = "ListMultipartUploadsResult", IsNullable = true)]
    public class ListMultipartUploadsResult
    {
        // Namespace = "http://s3.amazonaws.com/doc/2006-03-01/"

        #region Public-Members

        /// <summary>
        /// Bucket name.
        /// </summary>
        [XmlElement(ElementName = "Bucket", IsNullable = true)]
        public string? Bucket { get; set; } = null;

        /// <summary>
        /// Key marker supplied in the request.
        /// </summary>
        [XmlElement(ElementName = "KeyMarker", IsNullable = true)]
        public string? KeyMarker { get; set; } = null;

        /// <summary>
        /// Upload ID marker supplied in the request.
        /// </summary>
        [XmlElement(ElementName = "UploadIdMarker", IsNullable = true)]
        public string? UploadIdMarker { get; set; } = null;

        /// <summary>
        /// Key marker to use to list the next page.
        /// </summary>
        [XmlElement(ElementName = "NextKeyMarker", IsNullable = true)]
        public string? NextKeyMarker { get; set; } = null;

        /// <summary>
        /// Upload ID marker to use to list the next page.
        /// </summary>
        [XmlElement(ElementName = "NextUploadIdMarker", IsNullable = true)]
        public string? NextUploadIdMarker { get; set; } = null;

        /// <summary>
        /// Prefix supplied in the request.
        /// </summary>
        [XmlElement(ElementName = "Prefix", IsNullable = true)]
        public string? Prefix { get; set; } = null;

        /// <summary>
        /// Maximum number of uploads the server was asked to return.  Minimum is 0.  Default is 1000.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a negative value.</exception>
        [XmlElement(ElementName = "MaxUploads")]
        public int MaxUploads
        {
            get
            {
                return _MaxUploads;
            }
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(MaxUploads));
                _MaxUploads = value;
            }
        }

        /// <summary>
        /// Indicates whether more uploads remain to be listed.
        /// </summary>
        [XmlElement(ElementName = "IsTruncated")]
        public bool IsTruncated { get; set; } = false;

        /// <summary>
        /// In-progress uploads in this page.
        /// </summary>
        [XmlElement(ElementName = "Upload", IsNullable = true)]
        public List<MultipartUpload> Uploads
        {
            get
            {
                return _Uploads;
            }
            set
            {
                _Uploads = value ?? new List<MultipartUpload>();
            }
        }

        #endregion

        #region Private-Members

        private int _MaxUploads = 1000;
        private List<MultipartUpload> _Uploads = new List<MultipartUpload>();

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public ListMultipartUploadsResult()
        {

        }

        #endregion

        #region Public-Methods

        #endregion

        #region Private-Methods

        #endregion
    }
}
