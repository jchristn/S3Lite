namespace Test.Shared
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Collections.Specialized;
    using System.IO;
    using System.Linq;
    using System.Net;
    using System.Net.Http;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;
    using S3Lite.ApiObjects;
    using Touchstone.Core;

    /// <summary>
    /// Assertion helpers for the S3Lite test suites.
    /// </summary>
    internal static class S3LiteAssert
    {
        internal static void AssertByteArraysEqual(byte[] expected, byte[] actual, string label)
        {
            if (expected == null) throw new ArgumentNullException(nameof(expected));
            if (actual == null) throw new ArgumentNullException(nameof(actual));

            if (expected.Length != actual.Length)
            {
                throw new InvalidOperationException(
                    "Expected " + label + " length " + expected.Length.ToString() + " but found " + actual.Length.ToString() + ".");
            }

            for (int i = 0; i < expected.Length; i++)
            {
                if (expected[i] != actual[i])
                {
                    throw new InvalidOperationException(
                        "Expected " + label + " byte " + i.ToString() + " to be " + expected[i].ToString() + " but found " + actual[i].ToString() + ".");
                }
            }
        }

        internal static void AssertEqual(bool expected, bool actual, string label)
        {
            if (expected != actual)
            {
                throw new InvalidOperationException(
                    "Expected " + label + " to be " + expected.ToString() + " but was " + actual.ToString() + ".");
            }
        }

        internal static void AssertEqual(int expected, int actual, string label)
        {
            if (expected != actual)
            {
                throw new InvalidOperationException(
                    "Expected " + label + " to be " + expected.ToString() + " but was " + actual.ToString() + ".");
            }
        }

        internal static void AssertEqual(long expected, long actual, string label)
        {
            if (expected != actual)
            {
                throw new InvalidOperationException(
                    "Expected " + label + " to be " + expected.ToString() + " but was " + actual.ToString() + ".");
            }
        }

        internal static void AssertEqual(string? expected, string? actual, string label)
        {
            if (!String.Equals(expected, actual, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Expected " + label + " to be '" + expected + "' but was '" + actual + "'.");
            }
        }

        internal static void AssertFalse(bool condition, string message)
        {
            if (condition) throw new InvalidOperationException(message);
        }

        internal static void AssertNotNull(object? value, string label)
        {
            if (value == null)
            {
                throw new InvalidOperationException("Expected " + label + " to be non-null.");
            }
        }

        internal static void AssertNull(object? value, string label)
        {
            if (value != null)
            {
                throw new InvalidOperationException("Expected " + label + " to be null.");
            }
        }

        internal static void AssertSame(object? expected, object? actual, string label)
        {
            if (!Object.ReferenceEquals(expected, actual))
            {
                throw new InvalidOperationException("Expected " + label + " to reference the supplied instance.");
            }
        }

        internal static void AssertThrows<TException>(Action action, Action<TException>? validator = null) where TException : Exception
        {
            if (action == null) throw new ArgumentNullException(nameof(action));

            // The failure is raised outside the try block so it cannot be swallowed when TException is
            // InvalidOperationException (or a base type of it).
            TException? caught = null;

            try
            {
                action();
            }
            catch (TException exception)
            {
                caught = exception;
            }

            if (caught == null)
                throw new InvalidOperationException("Expected exception of type " + typeof(TException).Name + " was not thrown.");

            validator?.Invoke(caught);
        }

        internal static async Task AssertThrowsAsync<TException>(Func<Task> action, Action<TException>? validator = null) where TException : Exception
        {
            if (action == null) throw new ArgumentNullException(nameof(action));

            // The failure is raised outside the try block so it cannot be swallowed when TException is
            // InvalidOperationException (or a base type of it).
            TException? caught = null;

            try
            {
                await action().ConfigureAwait(false);
            }
            catch (TException exception)
            {
                caught = exception;
            }

            if (caught == null)
                throw new InvalidOperationException("Expected exception of type " + typeof(TException).Name + " was not thrown.");

            validator?.Invoke(caught);
        }

        internal static void AssertTrue(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        internal static void AssertWebException(WebException exception, int expectedStatusCode, string expectedErrorCode, string? expectedKey = null)
        {
            if (exception == null) throw new ArgumentNullException(nameof(exception));

            object? statusCode = exception.Data["StatusCode"];
            if (statusCode is not int typedStatusCode)
            {
                throw new InvalidOperationException("WebException did not include an integer StatusCode.");
            }

            AssertEqual(expectedStatusCode, typedStatusCode, "web exception status code");

            if (!String.IsNullOrWhiteSpace(expectedErrorCode))
            {
                object? errorCode = exception.Data["ErrorCode"];
                AssertEqual(expectedErrorCode, errorCode?.ToString(), "web exception error code");
            }

            if (!String.IsNullOrWhiteSpace(expectedKey))
            {
                object? key = exception.Data["Key"];
                AssertEqual(expectedKey, key?.ToString(), "web exception key");
            }

            object? url = exception.Data["URL"];
            AssertTrue(url != null && !String.IsNullOrWhiteSpace(url.ToString()), "WebException should include a URL.");
        }

        internal static void AssertAllocatedLessThanQuarter(long allocated, long objectLength, string label)
        {
            // A buffering implementation allocates at least the object size (64 MB); a streaming one allocates
            // only transport buffers.  Allocation is process-wide, so the in-process synthetic server counts too.
            long limit = objectLength / 4;
            AssertTrue(
                allocated < limit,
                "Expected the " + label + " of " + objectLength.ToString() + " bytes to allocate less than " + limit.ToString()
                + " bytes, but it allocated " + allocated.ToString() + " bytes; the object appears to be buffered in memory.");
        }
    }
}
