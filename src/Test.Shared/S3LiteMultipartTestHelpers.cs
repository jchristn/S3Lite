namespace Test.Shared
{
    using System;
    using System.IO;
    using S3Lite;

    /// <summary>
    /// Helpers shared by the multipart test classes.
    /// </summary>
    internal static class S3LiteMultipartTestHelpers
    {
        /// <summary>
        /// Part size used by synthetic multipart tests: 64 KiB.
        /// </summary>
        internal const int SmallPartSize = 64 * 1024;

        /// <summary>
        /// Options that force multipart with small parts, for synthetic tests.
        /// </summary>
        /// <param name="concurrency">Maximum concurrent parts.</param>
        /// <returns>Options.</returns>
        internal static MultipartUploadOptions SmallOptions(int concurrency = 1)
        {
            MultipartUploadOptions options = new MultipartUploadOptions();
            options.MinimumPartSize = 1;
            options.MultipartThreshold = 0;
            options.PartSize = SmallPartSize;
            options.MaxConcurrentParts = concurrency;
            options.AbortTimeout = TimeSpan.FromSeconds(10);
            return options;
        }

        /// <summary>
        /// Write a pattern file of the given length to the temp directory.
        /// </summary>
        /// <param name="length">Length in bytes.</param>
        /// <returns>Path; the caller deletes it.</returns>
        internal static string WritePatternFile(long length)
        {
            string path = Path.Combine(Path.GetTempPath(), "s3lite-mpu-" + Guid.NewGuid().ToString("N") + ".bin");
            using (FileStream file = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            using (S3LitePatternStream source = new S3LitePatternStream(length))
            {
                source.CopyTo(file, 81920);
            }

            return path;
        }

        /// <summary>
        /// Delete a file, ignoring failures.
        /// </summary>
        /// <param name="path">Path.</param>
        internal static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
