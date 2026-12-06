namespace S3Lite
{
    using System;
    using System.IO;
    using System.Security.Cryptography;

    /// <summary>
    /// Hashing and hex helpers used for request signing and integrity headers.
    /// Thread safe: every method is stateless.
    /// </summary>
    internal static class S3Hashing
    {
        /// <summary>
        /// Generate a SHA-256 hash for a stream.  A seekable stream is rewound before and after hashing.
        /// A null stream hashes as empty.
        /// </summary>
        /// <param name="stream">Stream, may be null.</param>
        /// <returns>Hash.</returns>
        internal static byte[] Sha256(Stream? stream)
        {
            if (stream == null) return FromHex(Constants.EmptySha256Hash);

            using (SHA256 sha256 = SHA256.Create())
            {
                if (stream.CanSeek) stream.Seek(0, SeekOrigin.Begin);
                byte[] hash = sha256.ComputeHash(stream);
                if (stream.CanSeek) stream.Seek(0, SeekOrigin.Begin);
                return hash;
            }
        }

        /// <summary>
        /// Generate a SHA-256 hash for a byte array.  A null array hashes as empty.
        /// </summary>
        /// <param name="data">Byte array, may be null.</param>
        /// <returns>Hash.</returns>
        internal static byte[] Sha256(byte[]? data)
        {
            if (data == null) data = Array.Empty<byte>();

            using (SHA256 sha256 = SHA256.Create())
            {
                return sha256.ComputeHash(data);
            }
        }

        /// <summary>
        /// Generate a base64-encoded MD5 digest for a byte array, suitable for the Content-MD5 header.
        /// </summary>
        /// <param name="data">Byte array, may be null.</param>
        /// <returns>Base64-encoded MD5 digest.</returns>
        internal static string Md5Base64(byte[]? data)
        {
            if (data == null) data = Array.Empty<byte>();

            using (MD5 md5 = MD5.Create())
            {
                return Convert.ToBase64String(md5.ComputeHash(data));
            }
        }

        /// <summary>
        /// Convert bytes to an uppercase hex string.
        /// </summary>
        /// <param name="bytes">Bytes.</param>
        /// <returns>Hex string.</returns>
        internal static string ToHex(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            return BitConverter.ToString(bytes).Replace("-", "");
        }

        /// <summary>
        /// Convert a hex string to bytes.
        /// </summary>
        /// <param name="hex">Hex string with an even number of characters.</param>
        /// <returns>Bytes.</returns>
        internal static byte[] FromHex(string hex)
        {
            if (hex == null) throw new ArgumentNullException(nameof(hex));
            if (hex.Length % 2 != 0) throw new ArgumentException("A hex string must have an even number of characters.", nameof(hex));

            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < hex.Length; i += 2)
                bytes[i / 2] = Convert.ToByte(hex.Substring(i, 2), 16);
            return bytes;
        }
    }
}
