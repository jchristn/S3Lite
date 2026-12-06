namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Net;
    using System.Threading;
    using S3Lite.ApiObjects;

    /// <summary>
    /// In-memory state of the synthetic server: buckets, objects, generated objects, sink buckets, and extra response headers.
    /// Thread safe: bucket state is guarded by a ReaderWriterLockSlim, the smaller sets by their own locks.
    /// </summary>
    internal sealed class S3LiteSyntheticStore : IDisposable
    {
        private readonly Dictionary<string, S3LiteSyntheticBucket> _Buckets = new Dictionary<string, S3LiteSyntheticBucket>(StringComparer.Ordinal);
        private readonly ReaderWriterLockSlim _BucketsLock = new ReaderWriterLockSlim();
        private readonly Dictionary<string, long> _GeneratedObjects = new Dictionary<string, long>(StringComparer.Ordinal);
        private readonly HashSet<string> _SinkBuckets = new HashSet<string>(StringComparer.Ordinal);
        private readonly NameValueCollection _RepeatedObjectResponseHeaders = new NameValueCollection(StringComparer.OrdinalIgnoreCase);
        private readonly Owner _Owner = new Owner("synthetic-owner-id", "synthetic-owner");
        private readonly string _DefaultRegion;

        /// <summary>
        /// Owner reported in listings.
        /// </summary>
        internal Owner Owner
        {
            get
            {
                return _Owner;
            }
        }

        /// <summary>
        /// Region used for buckets created without a location constraint.
        /// </summary>
        internal string DefaultRegion
        {
            get
            {
                return _DefaultRegion;
            }
        }

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="defaultRegion">Default bucket region.</param>
        internal S3LiteSyntheticStore(string defaultRegion)
        {
            if (String.IsNullOrWhiteSpace(defaultRegion)) throw new ArgumentNullException(nameof(defaultRegion));
            _DefaultRegion = defaultRegion;
        }

        /// <summary>
        /// Run a function under the read lock.
        /// </summary>
        /// <typeparam name="T">Result type.</typeparam>
        /// <param name="read">Function given the bucket map; must not modify it.</param>
        /// <returns>Result.</returns>
        internal T Read<T>(Func<Dictionary<string, S3LiteSyntheticBucket>, T> read)
        {
            _BucketsLock.EnterReadLock();
            try
            {
                return read(_Buckets);
            }
            finally
            {
                _BucketsLock.ExitReadLock();
            }
        }

        /// <summary>
        /// Run a function under the write lock.
        /// </summary>
        /// <typeparam name="T">Result type.</typeparam>
        /// <param name="write">Function given the bucket map.</param>
        /// <returns>Result.</returns>
        internal T Write<T>(Func<Dictionary<string, S3LiteSyntheticBucket>, T> write)
        {
            _BucketsLock.EnterWriteLock();
            try
            {
                return write(_Buckets);
            }
            finally
            {
                _BucketsLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// True if the bucket exists.
        /// </summary>
        /// <param name="bucketName">Bucket.</param>
        /// <returns>True if present.</returns>
        internal bool BucketExists(string bucketName)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            return Read<bool>(buckets => buckets.ContainsKey(bucketName));
        }

        /// <summary>
        /// Get an object, throwing when the bucket or object is missing.
        /// </summary>
        /// <param name="bucketName">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <returns>Object.</returns>
        internal S3LiteSyntheticObject GetObject(string bucketName, string key)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            if (String.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));

            return Read<S3LiteSyntheticObject>(buckets =>
            {
                if (!buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                    throw new InvalidOperationException("Bucket '" + bucketName + "' does not exist.");
                if (!bucket.Objects.TryGetValue(key, out S3LiteSyntheticObject? obj) || obj == null)
                    throw new InvalidOperationException("Object '" + key + "' does not exist in bucket '" + bucketName + "'.");
                return obj;
            });
        }

        /// <summary>
        /// Region of a bucket, throwing when it is missing.
        /// </summary>
        /// <param name="bucketName">Bucket.</param>
        /// <returns>Region.</returns>
        internal string GetBucketRegion(string bucketName)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));

            return Read<string>(buckets =>
            {
                if (!buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                    throw new InvalidOperationException("Bucket '" + bucketName + "' does not exist.");
                return bucket.Region;
            });
        }

        /// <summary>
        /// True if the object exists.
        /// </summary>
        /// <param name="bucketName">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <returns>True if present.</returns>
        internal bool ObjectExists(string bucketName, string key)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            if (String.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));

            return Read<bool>(buckets => buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) && bucket != null && bucket.Objects.ContainsKey(key));
        }

        /// <summary>
        /// Add a bucket.
        /// </summary>
        /// <param name="bucketName">Bucket.</param>
        /// <param name="region">Region, or null for the default.</param>
        internal void SeedBucket(string bucketName, string? region = null)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            string targetRegion = String.IsNullOrWhiteSpace(region) ? _DefaultRegion : region;

            Write<bool>(buckets =>
            {
                if (buckets.ContainsKey(bucketName)) throw new InvalidOperationException("Bucket '" + bucketName + "' is already seeded.");
                buckets.Add(bucketName, new S3LiteSyntheticBucket(bucketName, targetRegion));
                return true;
            });
        }

        /// <summary>
        /// Add or replace an object.
        /// </summary>
        /// <param name="bucketName">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="data">Data, or null for empty.</param>
        /// <param name="contentType">Content type.</param>
        internal void SeedObject(string bucketName, string key, byte[]? data, string? contentType)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            if (String.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));

            Write<bool>(buckets =>
            {
                if (!buckets.TryGetValue(bucketName, out S3LiteSyntheticBucket? bucket) || bucket == null)
                    throw new InvalidOperationException("Bucket '" + bucketName + "' does not exist.");
                bucket.Objects[key] = new S3LiteSyntheticObject(key, data, contentType);
                return true;
            });
        }

        /// <summary>
        /// Register a generated object of the given length.
        /// </summary>
        /// <param name="bucketName">Bucket; must exist.</param>
        /// <param name="key">Key.</param>
        /// <param name="length">Length.</param>
        internal void SeedGeneratedObject(string bucketName, string key, long length)
        {
            if (String.IsNullOrWhiteSpace(bucketName)) throw new ArgumentNullException(nameof(bucketName));
            if (String.IsNullOrWhiteSpace(key)) throw new ArgumentNullException(nameof(key));
            if (length < 0) throw new ArgumentOutOfRangeException(nameof(length));
            if (!BucketExists(bucketName)) throw new InvalidOperationException("Bucket '" + bucketName + "' does not exist.");

            lock (_GeneratedObjects)
            {
                _GeneratedObjects[bucketName + "/" + key] = length;
            }
        }

        /// <summary>
        /// Look up a generated object.
        /// </summary>
        /// <param name="bucketName">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="length">Length when found.</param>
        /// <returns>True if the object is generated.</returns>
        internal bool TryGetGeneratedObject(string bucketName, string key, out long length)
        {
            lock (_GeneratedObjects)
            {
                return _GeneratedObjects.TryGetValue(bucketName + "/" + key, out length);
            }
        }

        /// <summary>
        /// Add a sink bucket, whose uploads are hashed and discarded.
        /// </summary>
        /// <param name="bucketName">Bucket.</param>
        internal void SeedSinkBucket(string bucketName)
        {
            SeedBucket(bucketName);
            lock (_SinkBuckets)
            {
                _SinkBuckets.Add(bucketName);
            }
        }

        /// <summary>
        /// True if the bucket is a sink bucket.
        /// </summary>
        /// <param name="bucketName">Bucket.</param>
        /// <returns>True if sink.</returns>
        internal bool IsSinkBucket(string bucketName)
        {
            lock (_SinkBuckets)
            {
                return _SinkBuckets.Contains(bucketName);
            }
        }

        /// <summary>
        /// Add a header emitted on object GET and HEAD responses; adding a name more than once repeats the header.
        /// </summary>
        /// <param name="name">Header name.</param>
        /// <param name="value">Header value.</param>
        internal void AddRepeatedObjectResponseHeader(string name, string value)
        {
            if (String.IsNullOrWhiteSpace(name)) throw new ArgumentNullException(nameof(name));
            if (value == null) throw new ArgumentNullException(nameof(value));

            lock (_RepeatedObjectResponseHeaders)
            {
                _RepeatedObjectResponseHeaders.Add(name, value);
            }
        }

        /// <summary>
        /// Copy the repeated object response headers into a response.
        /// </summary>
        /// <param name="response">Response.</param>
        internal void ApplyRepeatedObjectResponseHeaders(HttpListenerResponse response)
        {
            lock (_RepeatedObjectResponseHeaders)
            {
                foreach (string? name in _RepeatedObjectResponseHeaders.AllKeys)
                {
                    if (name == null) continue;
                    string[]? values = _RepeatedObjectResponseHeaders.GetValues(name);
                    if (values == null) continue;
                    foreach (string value in values) response.Headers.Add(name, value);
                }
            }
        }

        /// <summary>
        /// Dispose.
        /// </summary>
        public void Dispose()
        {
            _BucketsLock.Dispose();
        }
    }
}
