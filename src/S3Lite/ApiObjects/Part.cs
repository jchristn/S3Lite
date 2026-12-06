namespace S3Lite.ApiObjects
{
    using System;
    using System.Xml.Serialization;

    /// <summary>
    /// A part listed by ListParts.
    /// </summary>
    [XmlRoot(ElementName = "Part", IsNullable = true)]
    public class Part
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
        /// Timestamp when the part was uploaded.
        /// </summary>
        [XmlElement(ElementName = "LastModified")]
        public DateTime LastModified { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// ETag of the part.
        /// </summary>
        [XmlElement(ElementName = "ETag", IsNullable = true)]
        public string? ETag { get; set; } = null;

        /// <summary>
        /// Size of the part in bytes.  Minimum is 0.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a negative value.</exception>
        [XmlElement(ElementName = "Size")]
        public long Size
        {
            get
            {
                return _Size;
            }
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException(nameof(Size));
                _Size = value;
            }
        }

        #endregion

        #region Private-Members

        private int _PartNumber = 1;
        private long _Size = 0;

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public Part()
        {

        }

        #endregion

        #region Public-Methods

        #endregion

        #region Private-Methods

        #endregion
    }
}
