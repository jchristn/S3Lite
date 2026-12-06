namespace S3Lite
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    /// <summary>
    /// Ordered set of query parameters for an S3 request URL.  Names and values are percent-encoded
    /// (RFC 3986, UTF-8) when rendered, matching the canonical query string used by SigV4.
    /// Not thread safe.
    /// </summary>
    internal sealed class S3QueryString
    {
        private readonly List<KeyValuePair<string, string?>> _Parameters = new List<KeyValuePair<string, string?>>();

        /// <summary>
        /// Number of parameters.
        /// </summary>
        internal int Count
        {
            get
            {
                return _Parameters.Count;
            }
        }

        /// <summary>
        /// Add a parameter with a value.  Null or empty values are skipped.
        /// </summary>
        /// <param name="name">Parameter name.</param>
        /// <param name="value">Parameter value, unencoded.</param>
        /// <returns>This instance.</returns>
        internal S3QueryString Add(string name, string? value)
        {
            if (String.IsNullOrEmpty(name)) throw new ArgumentNullException(nameof(name));
            if (String.IsNullOrEmpty(value)) return this;
            _Parameters.Add(new KeyValuePair<string, string?>(name, value));
            return this;
        }

        /// <summary>
        /// Add a value-less parameter, for example the uploads or delete subresource.
        /// </summary>
        /// <param name="name">Parameter name.</param>
        /// <returns>This instance.</returns>
        internal S3QueryString AddFlag(string name)
        {
            if (String.IsNullOrEmpty(name)) throw new ArgumentNullException(nameof(name));
            _Parameters.Add(new KeyValuePair<string, string?>(name, null));
            return this;
        }

        /// <summary>
        /// Render the query string, including the leading question mark, or an empty string when there are no parameters.
        /// </summary>
        /// <returns>Query string.</returns>
        public override string ToString()
        {
            if (_Parameters.Count < 1) return "";

            StringBuilder sb = new StringBuilder();
            sb.Append('?');

            for (int i = 0; i < _Parameters.Count; i++)
            {
                if (i > 0) sb.Append('&');
                sb.Append(Helpers.UriEncode(_Parameters[i].Key));
                if (_Parameters[i].Value != null)
                {
                    sb.Append('=');
                    sb.Append(Helpers.UriEncode(_Parameters[i].Value ?? ""));
                }
            }

            return sb.ToString();
        }
    }
}
