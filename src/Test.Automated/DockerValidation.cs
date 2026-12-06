namespace Test.Automated
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Threading.Tasks;
    using Test.Shared;
    using Touchstone.Cli;

    /// <summary>
    /// Runs the full suite against MinIO and Less3 in throwaway Docker containers (--docker).
    /// Containers and scratch files are always removed, including after failures and Ctrl+C.
    /// </summary>
    internal static class DockerValidation
    {
        /// <summary>
        /// Run the requested targets.
        /// </summary>
        /// <param name="baseSettings">Settings from the command line; verbose and cleanup flags carry over.</param>
        /// <param name="options">Host options.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>0 when every target passed, otherwise the first non-zero exit code.</returns>
        internal static async Task<int> RunAsync(S3LiteTestSettings baseSettings, AutomatedOptions options, CancellationToken cancellationToken)
        {
            string version;

            try
            {
                version = await S3LiteDocker.EnsureAvailableAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException e)
            {
                Console.WriteLine("--docker requires Docker: " + e.Message);
                return ConsoleRunner.ExitFailure;
            }

            Console.WriteLine("Docker server " + version);
            Dictionary<string, int> outcomes = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (string target in options.DockerTargets)
            {
                IS3LiteDockerServer server = target == "minio"
                    ? new S3LiteDockerMinio(options.MinioImage)
                    : new S3LiteDockerLess3(options.Less3Image);

                int exitCode;

                await using (server.ConfigureAwait(false))
                {
                    Console.WriteLine("");
                    Console.WriteLine("=== " + server.Name + " (" + server.Image + ") ===");

                    S3LiteTestSettings settings;
                    try
                    {
                        settings = await server.StartAsync(cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception e) when (!(e is OperationCanceledException))
                    {
                        Console.WriteLine("Could not start " + server.Name + ": " + e.Message);
                        outcomes[server.Name] = ConsoleRunner.ExitFailure;
                        continue;
                    }

                    settings.Verbose = baseSettings.Verbose;
                    settings.Logger = baseSettings.Logger;
                    settings.SkipCleanup = baseSettings.SkipCleanup;
                    S3LiteTestSettings.Configure(settings);

                    ConsoleRunnerOptions runnerOptions = new ConsoleRunnerOptions();
                    runnerOptions.JsonResultsPath = ResultsPathFor(options.ResultsPath, server.Name);
                    exitCode = await ConsoleRunner.RunAsync(S3LiteTestSuites.All, runnerOptions, cancellationToken).ConfigureAwait(false);
                }

                outcomes[server.Name] = exitCode;
                if (cancellationToken.IsCancellationRequested) break;
            }

            Console.WriteLine("");
            Console.WriteLine("Docker validation summary:");
            int overall = 0;
            foreach (KeyValuePair<string, int> outcome in outcomes)
            {
                Console.WriteLine("  " + outcome.Key.PadRight(8) + (outcome.Value == 0 ? "PASS" : "FAIL (exit " + outcome.Value + ")"));
                if (outcome.Value != 0 && overall == 0) overall = outcome.Value;
            }

            return overall;
        }

        private static string? ResultsPathFor(string? resultsPath, string serverName)
        {
            if (String.IsNullOrEmpty(resultsPath)) return null;
            string directory = Path.GetDirectoryName(resultsPath) ?? String.Empty;
            string name = Path.GetFileNameWithoutExtension(resultsPath) + "-" + serverName + Path.GetExtension(resultsPath);
            return Path.Combine(directory, name);
        }
    }
}
