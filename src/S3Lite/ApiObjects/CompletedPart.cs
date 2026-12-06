namespace S3Lite.ApiObjects
{
    using System;
    using System.Xml.Serialization;

    /// <summary>
    /// A part that has been uploaded, identified by its part number and ETag.  Returned by
    /// <see cref="S3Lite.MultipartApis.UploadPartAsync"/> and supplied to
    /// <see cref="S3Lite.MultipartApis.CompleteMultipartUploadAsync"/>.
    /// </summary>
    [XmlRoot(ElementName = "Part", IsNullable = true)]
    public class CompletedPart
    {
        // Namespace = "http://s3.amazonaws.com/doc/2006-03-01/"

        #region Public-Members

        /// <summary>
        /// Part number.  Minimum is 1, maximum is 10000.  Default is 1.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set below 1 or above 10000.</exception>
        [XmlElement(ElementName = "PartNumber")]
        public int PartNumber
        {
            get
            {
                return _PartNumber;
            }
            set
            {
                if (value < 1 || value > 10000) throw new ArgumentOutOfRangeException(nameof(PartNumber));
                _PartNumber = value;
            }
        }

        /// <summary>
        /// ETag returned by the server for the part, including the surrounding quotes.
        /// </summary>
        [XmlElement(ElementName = "ETag", IsNullable = true)]
        public string? ETag { get; set; } = null;

        /// <summary>
        /// Number of bytes in the part.  Not part of the XML document; informational only.
        /// </summary>
        [XmlIgnore]
        public long Size { get; set; } = 0;

        #endregion

        #region Private-Members

        private int _PartNumber = 1;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public CompletedPart()
        {

        }

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="partNumber">Part number.  Minimum is 1, maximum is 10000.</param>
        /// <param name="etag">ETag returned by the server for the part.</param>
        /// <param name="size">Number of bytes in the part.  Informational only.</param>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="partNumber"/> is below 1 or above 10000.</exception>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="etag"/> is null or empty.</exception>
        public CompletedPart(int partNumber, string etag, long size = 0)
        {
            if (String.IsNullOrEmpty(etag)) throw new ArgumentNullException(nameof(etag));
            PartNumber = partNumber;
            ETag = etag;
            Size = size;
        }

        #endregion

        #region Public-Methods

        #endregion

        #region Private-Methods

        #endregion
    }
}
