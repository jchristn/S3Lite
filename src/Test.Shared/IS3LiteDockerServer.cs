namespace Test.Shared
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// An S3-compatible server running in a throwaway Docker container for live validation.
    /// Disposing removes the container and any scratch files.
    /// </summary>
    public interface IS3LiteDockerServer : IAsyncDisposable
    {
        /// <summary>
        /// Short name, for example minio or less3.
        /// </summary>
        string Name { get; }

        /// <summary>
        /// Image in use.
        /// </summary>
        string Image { get; }

        /// <summary>
        /// Start the container, wait until it is healthy, prepare it (bucket, signature validation), and return test
        /// settings that point at it.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Settings for the live suites.</returns>
        Task<S3LiteTestSettings> StartAsync(CancellationToken cancellationToken);
    }
}
