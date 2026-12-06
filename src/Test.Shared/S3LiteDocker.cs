namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Net.Http;
    using System.Threading;
    using System.Threading.Tasks;

    /// <summary>
    /// Minimal docker CLI wrapper used by the live-validation harness.  Tracks the containers it starts so they can be
    /// removed on process exit or Ctrl+C.
    /// </summary>
    public static class S3LiteDocker
    {
        private static readonly HashSet<string> _Containers = new HashSet<string>(StringComparer.Ordinal);
        private static readonly object _Lock = new object();

        /// <summary>
        /// Run the docker CLI.
        /// </summary>
        /// <param name="arguments">Arguments, each passed as one argument (no shell parsing).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Result.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the docker CLI cannot be started.</exception>
        public static async Task<S3LiteDockerResult> RunAsync(IEnumerable<string> arguments, CancellationToken cancellationToken = default)
        {
            if (arguments == null) throw new ArgumentNullException(nameof(arguments));

            ProcessStartInfo info = new ProcessStartInfo("docker");
            foreach (string argument in arguments) info.ArgumentList.Add(argument);
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            info.UseShellExecute = false;

            using (Process process = new Process())
            {
                process.StartInfo = info;

                try
                {
                    process.Start();
                }
                catch (Exception e)
                {
                    throw new InvalidOperationException("The docker CLI could not be started. Install Docker and make sure 'docker' is on the PATH.", e);
                }

                Task<string> output = process.StandardOutput.ReadToEndAsync(cancellationToken);
                Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
                await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
                return new S3LiteDockerResult(process.ExitCode, (await output.ConfigureAwait(false)).Trim(), (await error.ConfigureAwait(false)).Trim());
            }
        }

        /// <summary>
        /// Run the docker CLI and throw when it fails.
        /// </summary>
        /// <param name="arguments">Arguments.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Standard output.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the command exits with a non-zero code.</exception>
        public static async Task<string> RunCheckedAsync(IEnumerable<string> arguments, CancellationToken cancellationToken = default)
        {
            List<string> list = new List<string>(arguments);
            S3LiteDockerResult result = await RunAsync(list, cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded)
                throw new InvalidOperationException("docker " + String.Join(" ", list) + " failed with exit code " + result.ExitCode + ": " + result.Error);
            return result.Output;
        }

        /// <summary>
        /// Verify that the docker CLI and daemon are available.
        /// </summary>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Docker server version.</returns>
        /// <exception cref="InvalidOperationException">Thrown when docker is missing or the daemon is not running.</exception>
        public static async Task<string> EnsureAvailableAsync(CancellationToken cancellationToken = default)
        {
            S3LiteDockerResult result = await RunAsync(new[] { "version", "--format", "{{.Server.Version}}" }, cancellationToken).ConfigureAwait(false);
            if (!result.Succeeded || String.IsNullOrEmpty(result.Output))
                throw new InvalidOperationException("The Docker daemon is not available (" + (String.IsNullOrEmpty(result.Error) ? "no server version" : result.Error) + "). Start Docker and try again.");
            return result.Output;
        }

        /// <summary>
        /// Start a detached container and track it for cleanup.
        /// </summary>
        /// <param name="name">Container name.</param>
        /// <param name="arguments">Arguments after 'docker run -d --name name'.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Task.</returns>
        public static async Task StartContainerAsync(string name, IEnumerable<string> arguments, CancellationToken cancellationToken = default)
        {
            if (String.IsNullOrEmpty(name)) throw new ArgumentNullException(nameof(name));
            List<string> list = new List<string> { "run", "-d", "--name", name };
            list.AddRange(arguments);
            lock (_Lock) _Containers.Add(name);
            await RunCheckedAsync(list, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Remove a container, ignoring failures.
        /// </summary>
        /// <param name="name">Container name.</param>
        /// <returns>Task.</returns>
        public static async Task RemoveContainerAsync(string name)
        {
            if (String.IsNullOrEmpty(name)) return;

            try
            {
                await RunAsync(new[] { "rm", "-f", name }).ConfigureAwait(false);
            }
            catch (Exception)
            {
            }

            lock (_Lock) _Containers.Remove(name);
        }

        /// <summary>
        /// Remove every container started by this process.  Safe to call from exit and Ctrl+C handlers.
        /// </summary>
        public static void RemoveAllContainers()
        {
            List<string> names;
            lock (_Lock) names = new List<string>(_Containers);
            foreach (string name in names) RemoveContainerAsync(name).GetAwaiter().GetResult();
        }

        /// <summary>
        /// Poll a URL until it returns a 2xx status.
        /// </summary>
        /// <param name="url">URL.</param>
        /// <param name="timeout">Maximum time to wait.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>Task.</returns>
        /// <exception cref="TimeoutException">Thrown when the URL is not healthy in time.</exception>
        public static async Task WaitForHttpAsync(string url, TimeSpan timeout, CancellationToken cancellationToken = default)
        {
            DateTime deadline = DateTime.UtcNow + timeout;
            string last = "no response";

            using (HttpClient client = new HttpClient())
            {
                client.Timeout = TimeSpan.FromSeconds(5);

                while (DateTime.UtcNow < deadline)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        using (HttpResponseMessage response = await client.GetAsync(url, cancellationToken).ConfigureAwait(false))
                        {
                            if ((int)response.StatusCode >= 200 && (int)response.StatusCode <= 299) return;
                            last = "status " + (int)response.StatusCode;
                        }
                    }
                    catch (HttpRequestException e)
                    {
                        last = e.Message;
                    }
                    catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        last = "timeout";
                    }

                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                }
            }

            throw new TimeoutException(url + " did not become healthy within " + timeout.TotalSeconds + " seconds (last: " + last + ").");
        }
    }
}
