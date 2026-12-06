namespace S3Lite.ApiObjects
{
    using System;
    using System.Collections.Generic;
    using System.Xml.Serialization;

    /// <summary>
    /// Result of a ListParts request.  When <see cref="IsTruncated"/> is true, pass <see cref="NextPartNumberMarker"/>
    /// as the part number marker to list the next page.
    /// </summary>
    [XmlRoot(ElementName = "ListPartsResult", IsNullable = true)]
    public class ListPartsResult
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
        /// Upload ID.
        /// </summary>
        [XmlElement(ElementName = "UploadId", IsNullable = true)]
        public string? UploadId { get; set; } = null;

        /// <summary>
        /// Part number after which this listing begins.  Minimum is 0.  Default is 0.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a negative value.</exception>
        [XmlElement(ElementName = "PartNumberMarker")]
        public int PartNumberMarker
        {
            get
            {
                return _PartNumberMarker;
            }
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(PartNumberMarker));
                _PartNumberMarker = value;
            }
        }

        /// <summary>
        /// Part number marker to use to list the next page.  Minimum is 0.  Default is 0.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a negative value.</exception>
        [XmlElement(ElementName = "NextPartNumberMarker")]
        public int NextPartNumberMarker
        {
            get
            {
                return _NextPartNumberMarker;
            }
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(NextPartNumberMarker));
                _NextPartNumberMarker = value;
            }
        }

        /// <summary>
        /// Maximum number of parts the server was asked to return.  Minimum is 0.  Default is 1000.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a negative value.</exception>
        [XmlElement(ElementName = "MaxParts")]
        public int MaxParts
        {
            get
            {
                return _MaxParts;
            }
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(MaxParts));
                _MaxParts = value;
            }
        }

        /// <summary>
        /// Indicates whether more parts remain to be listed.
        /// </summary>
        [XmlElement(ElementName = "IsTruncated")]
        public bool IsTruncated { get; set; } = false;

        /// <summary>
        /// Parts in this page, in ascending part number order.
        /// </summary>
        [XmlElement(ElementName = "Part", IsNullable = true)]
        public List<Part> Parts
        {
            get
            {
                return _Parts;
            }
            set
            {
                _Parts = value ?? new List<Part>();
            }
        }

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

        #endregion

        #region Private-Members

        private int _PartNumberMarker = 0;
        private int _NextPartNumberMarker = 0;
        private int _MaxParts = 1000;
        private List<Part> _Parts = new List<Part>();

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public ListPartsResult()
        {

        }

        #endregion

        #region Public-Methods

        #endregion

        #region Private-Methods

        #endregion
    }
}
