namespace S3Lite.ApiObjects
{
    using System;
    using System.Collections.Generic;
    using System.Xml.Serialization;

    /// <summary>
    /// Request payload for CompleteMultipartUpload: the parts that make up the object, in ascending part number order.
    /// </summary>
    [XmlRoot(ElementName = "CompleteMultipartUpload", IsNullable = true)]
    public class CompleteMultipartUpload
    {
        // Namespace = "http://s3.amazonaws.com/doc/2006-03-01/"

        #region Public-Members

        /// <summary>
        /// Parts that make up the object, in ascending part number order.
        /// </summary>
        [XmlElement(ElementName = "Part", IsNullable = true)]
        public List<CompletedPart> Parts
        {
            get
            {
                return _Parts;
            }
            set
            {
                _Parts = value ?? new List<CompletedPart>();
            }
        }

        #endregion

        #region Private-Members

        private List<CompletedPart> _Parts = new List<CompletedPart>();

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public CompleteMultipartUpload()
        {

        }

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="parts">Parts, in ascending part number order.</param>
        public CompleteMultipartUpload(List<CompletedPart> parts)
        {
            if (parts != null) Parts = parts;
        }

        #endregion

        #region Public-Methods

        #endregion

        #region Private-Methods

        #endregion
    }
}
