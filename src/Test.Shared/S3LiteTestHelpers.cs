namespace Test.Shared
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Net.Sockets;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using AWSSignatureGenerator;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;

    /// <summary>
    /// General helpers shared by the S3Lite test suites.
    /// </summary>
    internal static class S3LiteTestHelpers
    {
        internal static TestCaseDescriptor CreateWriteCaseOrSkip(
            S3LiteTestSettings settings,
            string suiteId,
            string caseId,
            string displayName,
            string bucketRequiredReason,
            string writeTestsSkippedReason,
            Func<CancellationToken, Task> executeAsync)
        {
            if (!settings.HasBucket) return CreateSkipCase(suiteId, caseId, displayName, bucketRequiredReason);
            if (settings.SkipWriteTests) return CreateSkipCase(suiteId, caseId, displayName, writeTestsSkippedReason);
            return new TestCaseDescriptor(suiteId, caseId, displayName, executeAsync);
        }

        internal static TestCaseDescriptor CreateSkipCase(string suiteId, string caseId, string displayName, string skipReason)
        {
            return new TestCaseDescriptor(
                suiteId,
                caseId,
                displayName,
                _ => Task.CompletedTask,
                skipReason: skipReason);
        }

        internal static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        internal static byte[] BytesFromHexString(string hex)
        {
            if (String.IsNullOrWhiteSpace(hex)) throw new ArgumentNullException(nameof(hex));
            if ((hex.Length % 2) != 0) throw new ArgumentException("Hex string length must be even.", nameof(hex));

            byte[] bytes = new byte[hex.Length / 2];

            for (int i = 0; i < hex.Length; i += 2)
            {
                bytes[i / 2] = Convert.ToByte(hex.Substring(i, 2), 16);
            }

            return bytes;
        }

        internal static string ModeId(RequestTransportMode mode)
        {
            return mode == RequestTransportMode.Internal ? "Internal" : "External";
        }

        internal static string ModeLabel(RequestTransportMode mode)
        {
            return mode == RequestTransportMode.Internal ? "internally-owned HttpClient" : "caller-supplied HttpClient";
        }

        internal static string PatternSha256(long length)
        {
            byte[] buffer = new byte[81920];
            long position = 0;

            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                while (position < length)
                {
                    int chunk = (int)Math.Min(buffer.Length, length - position);
                    S3LitePatternStream.Fill(buffer, 0, chunk, position);
                    hash.AppendData(buffer, 0, chunk);
                    position += chunk;
                }

                return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }
        }

        internal static bool ExceptionChainContains<TException>(Exception exception) where TException : Exception
        {
            Exception? current = exception;

            while (current != null)
            {
                if (current is TException) return true;

                if (current is AggregateException aggregate)
                {
                    foreach (Exception inner in aggregate.InnerExceptions)
                    {
                        if (ExceptionChainContains<TException>(inner)) return true;
                    }
                }

                current = current.InnerException;
            }

            return false;
        }

        internal static string GenerateBucketName()
        {
            return "bucket-" + Guid.NewGuid().ToString("N").Substring(0, 20);
        }

        internal static string GenerateObjectKey()
        {
            return "object-" + Guid.NewGuid().ToString("N") + ".txt";
        }

        internal static byte[] GetBytes(string value)
        {
            if (value == null) throw new ArgumentNullException(nameof(value));
            return Encoding.UTF8.GetBytes(value);
        }

        internal static int GetUnusedPort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        /// <summary>
        /// Call Stream.Read and return the count.  Used inside assertion lambdas that expect Read to throw, so the
        /// return value is consumed explicitly.
        /// </summary>
        /// <param name="stream">Stream.</param>
        /// <param name="buffer">Buffer.</param>
        /// <param name="offset">Offset.</param>
        /// <param name="count">Count.</param>
        /// <returns>Bytes read.</returns>
        internal static int ReadInto(Stream stream, byte[] buffer, int offset, int count)
        {
            return stream.Read(buffer, offset, count);
        }
    }
}
