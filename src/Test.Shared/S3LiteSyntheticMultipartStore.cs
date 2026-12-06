namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;
    using System.Threading;

    /// <summary>
    /// State for synthetic multipart uploads: uploads by ID with their parts in a per-upload temporary directory,
    /// fault-injection settings, and observations for tests.  Thread safe.
    /// </summary>
    internal sealed class S3LiteSyntheticMultipartStore : IDisposable
    {
        private readonly Dictionary<string, S3LiteSyntheticUpload> _Uploads = new Dictionary<string, S3LiteSyntheticUpload>(StringComparer.Ordinal);
        private readonly ReaderWriterLockSlim _Lock = new ReaderWriterLockSlim();
        private readonly string _Root;
        private int _InFlightParts = 0;
        private int _PeakInFlightParts = 0;
        private int _AbortCalls = 0;
        private int _PartsReceived = 0;
        private int _Disposed = 0;

        /// <summary>
        /// Minimum size of every part except the last, enforced at complete (EntityTooSmall).  Default is 0 (no minimum).
        /// </summary>
        internal long MinimumPartSize { get; set; } = 0;

        /// <summary>
        /// When set, uploads of this part number fail with 500 InternalError.  Default is null.
        /// </summary>
        internal int? FailPartNumber { get; set; } = null;

        /// <summary>
        /// When true, CompleteMultipartUpload returns 200 with an Error document.  Default is false.
        /// </summary>
        internal bool CompleteReturnsError { get; set; } = false;

        /// <summary>
        /// When true, AbortMultipartUpload fails with 500 InternalError.  Default is false.
        /// </summary>
        internal bool FailAbort { get; set; } = false;

        /// <summary>
        /// Delay applied to each part upload after its body is received.  Default is zero.
        /// </summary>
        internal TimeSpan PartDelay { get; set; } = TimeSpan.Zero;

        /// <summary>
        /// Highest number of part uploads observed in flight at the same time.
        /// </summary>
        internal int PeakInFlightParts
        {
            get
            {
                return Volatile.Read(ref _PeakInFlightParts);
            }
        }

        /// <summary>
        /// Number of AbortMultipartUpload requests received.
        /// </summary>
        internal int AbortCalls
        {
            get
            {
                return Volatile.Read(ref _AbortCalls);
            }
        }

        /// <summary>
        /// Number of UploadPart requests received.
        /// </summary>
        internal int PartsReceived
        {
            get
            {
                return Volatile.Read(ref _PartsReceived);
            }
        }

        /// <summary>
        /// Number of uploads in progress.
        /// </summary>
        internal int UploadCount
        {
            get
            {
                return Read<int>(uploads => uploads.Count);
            }
        }

        /// <summary>
        /// Instantiate.  Creates a temporary root directory for part files.
        /// </summary>
        internal S3LiteSyntheticMultipartStore()
        {
            _Root = Path.Combine(Path.GetTempPath(), "s3lite-synthetic-mpu-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_Root);
        }

        /// <summary>
        /// Reset fault injection and observations.
        /// </summary>
        internal void ResetFaults()
        {
            MinimumPartSize = 0;
            FailPartNumber = null;
            CompleteReturnsError = false;
            FailAbort = false;
            PartDelay = TimeSpan.Zero;
            Interlocked.Exchange(ref _PeakInFlightParts, 0);
            Interlocked.Exchange(ref _AbortCalls, 0);
            Interlocked.Exchange(ref _PartsReceived, 0);
        }

        /// <summary>
        /// Create an upload.  Upload IDs contain '+', '/', and '=' so every test exercises query encoding.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <param name="contentType">Content type.</param>
        /// <returns>Upload.</returns>
        internal S3LiteSyntheticUpload Create(string bucket, string key, string contentType)
        {
            string id = "mpu+" + Guid.NewGuid().ToString("N") + "/=";
            string dir = Path.Combine(_Root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            S3LiteSyntheticUpload upload = new S3LiteSyntheticUpload(id, bucket, key, contentType, dir);
            Write<bool>(uploads =>
            {
                uploads.Add(id, upload);
                return true;
            });
            return upload;
        }

        /// <summary>
        /// Find an upload for a bucket and key.
        /// </summary>
        /// <param name="uploadId">Upload ID.</param>
        /// <param name="bucket">Bucket.</param>
        /// <param name="key">Key.</param>
        /// <returns>Upload, or null when unknown.</returns>
        internal S3LiteSyntheticUpload? Find(string uploadId, string bucket, string key)
        {
            return Read<S3LiteSyntheticUpload?>(uploads =>
            {
                if (!uploads.TryGetValue(uploadId, out S3LiteSyntheticUpload? upload) || upload == null) return null;
                if (!String.Equals(upload.Bucket, bucket, StringComparison.Ordinal) || !String.Equals(upload.Key, key, StringComparison.Ordinal)) return null;
                return upload;
            });
        }

        /// <summary>
        /// Record a part, replacing any earlier part with the same number.
        /// </summary>
        /// <param name="upload">Upload.</param>
        /// <param name="part">Part.</param>
        /// <returns>False when the upload no longer exists (aborted or completed meanwhile).</returns>
        internal bool AddPart(S3LiteSyntheticUpload upload, S3LiteSyntheticPart part)
        {
            return Write<bool>(uploads =>
            {
                if (!uploads.ContainsKey(upload.UploadId)) return false;
                upload.Parts[part.PartNumber] = part;
                return true;
            });
        }

        /// <summary>
        /// Snapshot of the parts of an upload, in part number order.
        /// </summary>
        /// <param name="upload">Upload.</param>
        /// <returns>Parts.</returns>
        internal List<S3LiteSyntheticPart> PartsOf(S3LiteSyntheticUpload upload)
        {
            return Read<List<S3LiteSyntheticPart>>(uploads => upload.Parts.Values.ToList());
        }

        /// <summary>
        /// Remove an upload and delete its part files.
        /// </summary>
        /// <param name="uploadId">Upload ID.</param>
        /// <returns>True when the upload existed.</returns>
        internal bool Remove(string uploadId)
        {
            S3LiteSyntheticUpload? removed = Write<S3LiteSyntheticUpload?>(uploads =>
            {
                if (!uploads.TryGetValue(uploadId, out S3LiteSyntheticUpload? upload) || upload == null) return null;
                uploads.Remove(uploadId);
                return upload;
            });

            if (removed == null) return false;
            DeleteDirectory(removed.Directory);
            return true;
        }

        /// <summary>
        /// Uploads in a bucket, sorted by key and then upload ID.
        /// </summary>
        /// <param name="bucket">Bucket.</param>
        /// <param name="prefix">Key prefix, or null.</param>
        /// <returns>Uploads.</returns>
        internal List<S3LiteSyntheticUpload> List(string bucket, string? prefix)
        {
            return Read<List<S3LiteSyntheticUpload>>(uploads => uploads.Values
                .Where(u => String.Equals(u.Bucket, bucket, StringComparison.Ordinal))
                .Where(u => String.IsNullOrEmpty(prefix) || u.Key.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(u => u.Key, StringComparer.Ordinal)
                .ThenBy(u => u.UploadId, StringComparer.Ordinal)
                .ToList());
        }

        /// <summary>
        /// Mark a part upload as started.
        /// </summary>
        internal void PartStarted()
        {
            Interlocked.Increment(ref _PartsReceived);
            int now = Interlocked.Increment(ref _InFlightParts);
            int peak;
            do
            {
                peak = Volatile.Read(ref _PeakInFlightParts);
                if (now <= peak) break;
            }
            while (Interlocked.CompareExchange(ref _PeakInFlightParts, now, peak) != peak);
        }

        /// <summary>
        /// Mark a part upload as finished.
        /// </summary>
        internal void PartFinished()
        {
            Interlocked.Decrement(ref _InFlightParts);
        }

        /// <summary>
        /// Count an abort request.
        /// </summary>
        internal void AbortReceived()
        {
            Interlocked.Increment(ref _AbortCalls);
        }

        /// <summary>
        /// Delete all part files.
        /// </summary>
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _Disposed, 1) != 0) return;
            DeleteDirectory(_Root);
            _Lock.Dispose();
        }

        private T Read<T>(Func<Dictionary<string, S3LiteSyntheticUpload>, T> read)
        {
            _Lock.EnterReadLock();
            try
            {
                return read(_Uploads);
            }
            finally
            {
                _Lock.ExitReadLock();
            }
        }

        private T Write<T>(Func<Dictionary<string, S3LiteSyntheticUpload>, T> write)
        {
            _Lock.EnterWriteLock();
            try
            {
                return write(_Uploads);
            }
            finally
            {
                _Lock.ExitWriteLock();
            }
        }

        private static void DeleteDirectory(string path)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, true);
            }
            catch (IOException)
            {
                // A part file may still be open by a request that is being torn down; the OS temp cleanup handles it.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
