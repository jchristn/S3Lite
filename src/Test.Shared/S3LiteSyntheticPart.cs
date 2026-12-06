namespace Test.Shared
{
    using System;

    /// <summary>
    /// One uploaded part of a synthetic multipart upload, stored in a temporary file.
    /// </summary>
    internal sealed class S3LiteSyntheticPart
    {
        /// <summary>
        /// Part number.
        /// </summary>
        internal int PartNumber { get; }

        /// <summary>
        /// Path of the file holding the part data.
        /// </summary>
        internal string FilePath { get; }

        /// <summary>
        /// Part size in bytes.
        /// </summary>
        internal long Size { get; }

        /// <summary>
        /// MD5 of the part data.
        /// </summary>
        internal byte[] Md5 { get; }

        /// <summary>
        /// Unquoted ETag (lowercase hex MD5).
        /// </summary>
        internal string ETag
        {
            get
            {
                return Convert.ToHexString(Md5).ToLowerInvariant();
            }
        }

        /// <summary>
        /// Upload timestamp.
        /// </summary>
        internal DateTime LastModifiedUtc { get; } = DateTime.UtcNow;

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="partNumber">Part number.</param>
        /// <param name="filePath">File path.</param>
        /// <param name="size">Size.</param>
        /// <param name="md5">MD5 of the data.</param>
        internal S3LiteSyntheticPart(int partNumber, string filePath, long size, byte[] md5)
        {
            PartNumber = partNumber;
            FilePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
            Size = size;
            Md5 = md5 ?? throw new ArgumentNullException(nameof(md5));
        }
    }
}
