namespace S3Lite
{
    using System;
    using System.Collections.Specialized;
    using System.Text;

    internal class Helpers
    {
        internal static string UriEncode(string str)
        {
            if (str == null) return "";

            StringBuilder sb = new StringBuilder();
            foreach (byte b in Encoding.UTF8.GetBytes(str))
            {
                char c = (char)b;
                if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '~' || c == '.')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('%');
                    sb.Append(b.ToString("X2"));
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Read the last-modified timestamp from the x-amz-meta-s3b-last-modified object metadata header, parsed the same way
        /// as DateTime.Parse.  A missing or malformed value returns false rather than throwing.
        /// </summary>
        /// <param name="headers">Response headers.</param>
        /// <param name="lastModified">Parsed timestamp.</param>
        /// <returns>True if a timestamp was parsed.</returns>
        internal static bool TryParseLastModified(NameValueCollection headers, out DateTime lastModified)
        {
            lastModified = default(DateTime);
            if (headers == null) return false;

            string? value = headers.Get(Constants.HeaderS3bLastModified);
            if (String.IsNullOrEmpty(value)) return false;

            return DateTime.TryParse(value, out lastModified);
        }
    }
}
