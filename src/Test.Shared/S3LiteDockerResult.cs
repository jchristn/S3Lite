namespace Test.Shared
{
    using System;

    /// <summary>
    /// Result of one docker CLI invocation.
    /// </summary>
    public sealed class S3LiteDockerResult
    {
        /// <summary>
        /// Process exit code.
        /// </summary>
        public int ExitCode { get; }

        /// <summary>
        /// Standard output.
        /// </summary>
        public string Output { get; }

        /// <summary>
        /// Standard error.
        /// </summary>
        public string Error { get; }

        /// <summary>
        /// True when the exit code is 0.
        /// </summary>
        public bool Succeeded
        {
            get
            {
                return ExitCode == 0;
            }
        }

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="exitCode">Exit code.</param>
        /// <param name="output">Standard output.</param>
        /// <param name="error">Standard error.</param>
        public S3LiteDockerResult(int exitCode, string output, string error)
        {
            ExitCode = exitCode;
            Output = output ?? String.Empty;
            Error = error ?? String.Empty;
        }
    }
}
