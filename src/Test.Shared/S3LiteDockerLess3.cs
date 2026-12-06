namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;

    /// <summary>
    /// Less3 in a throwaway container, with signature validation enabled (its generated default is false).
    /// </summary>
    public sealed class S3LiteDockerLess3 : IS3LiteDockerServer
    {
        /// <summary>
        /// Default image.
        /// </summary>
        public const string DefaultImage = "jchristn77/less3:latest";

        private const string _Credential = "default";
        private const string _Bucket = "default";
        private const string _Region = "us-west-1";

        private readonly string _ContainerName = "s3lite-less3-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        private readonly string _ScratchDirectory = Path.Combine(Path.GetTempPath(), "s3lite-less3-" + Guid.NewGuid().ToString("N"));

        /// <inheritdoc />
        public string Name
        {
            get
            {
                return "less3";
            }
        }

        /// <inheritdoc />
        public string Image { get; }

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="image">Image, or null for <see cref="DefaultImage"/>.</param>
        public S3LiteDockerLess3(string? image = null)
        {
            Image = String.IsNullOrEmpty(image) ? DefaultImage : image;
        }

        /// <inheritdoc />
        public async Task<S3LiteTestSettings> StartAsync(CancellationToken cancellationToken)
        {
            foreach (string sub in new[] { "db", "logs", "temp", "disk" }) Directory.CreateDirectory(Path.Combine(_ScratchDirectory, sub));
            string systemJson = Path.Combine(_ScratchDirectory, "system.json");

            await ExtractSystemJsonAsync(systemJson, cancellationToken).ConfigureAwait(false);

            string json = File.ReadAllText(systemJson);
            string enabled = Regex.Replace(json, "\"ValidateSignatures\"\\s*:\\s*false", "\"ValidateSignatures\": true");
            if (!enabled.Contains("\"ValidateSignatures\": true"))
                throw new InvalidOperationException("Could not enable ValidateSignatures in the Less3 system.json from " + Image + ".");
            File.WriteAllText(systemJson, enabled);

            int port = S3LiteTestHelpers.GetUnusedPort();
            List<string> arguments = new List<string> { "-p", "127.0.0.1:" + port + ":8000", "-v", systemJson + ":/app/system.json" };
            foreach (string sub in new[] { "db", "logs", "temp", "disk" })
            {
                arguments.Add("-v");
                arguments.Add(Path.Combine(_ScratchDirectory, sub) + ":/app/" + sub);
            }

            arguments.Add(Image);
            await S3LiteDocker.StartContainerAsync(_ContainerName, arguments, cancellationToken).ConfigureAwait(false);
            await S3LiteDocker.WaitForHttpAsync("http://127.0.0.1:" + port + "/healthz", TimeSpan.FromSeconds(90), cancellationToken).ConfigureAwait(false);

            S3LiteTestSettings settings = new S3LiteTestSettings();
            settings.Endpoint = "127.0.0.1";
            settings.Port = port;
            settings.Region = _Region;
            settings.Protocol = ProtocolEnum.Http;
            settings.RequestStyle = RequestStyleEnum.PathStyle;
            settings.AccessKey = _Credential;
            settings.SecretKey = _Credential;
            settings.Bucket = _Bucket;
            return settings;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await S3LiteDocker.RemoveContainerAsync(_ContainerName).ConfigureAwait(false);

            try
            {
                if (Directory.Exists(_ScratchDirectory)) Directory.Delete(_ScratchDirectory, true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private async Task ExtractSystemJsonAsync(string destination, CancellationToken cancellationToken)
        {
            // Less3 writes its default system.json on first start, so run a short-lived container and copy it out.
            string initName = _ContainerName + "-init";

            try
            {
                await S3LiteDocker.StartContainerAsync(initName, new[] { Image }, cancellationToken).ConfigureAwait(false);

                for (int attempt = 0; attempt < 60; attempt++)
                {
                    S3LiteDockerResult copy = await S3LiteDocker.RunAsync(new[] { "cp", initName + ":/app/system.json", destination }, cancellationToken).ConfigureAwait(false);
                    if (copy.Succeeded && File.Exists(destination) && new FileInfo(destination).Length > 0) return;
                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                }

                throw new InvalidOperationException("Less3 did not write /app/system.json within 30 seconds.");
            }
            finally
            {
                await S3LiteDocker.RemoveContainerAsync(initName).ConfigureAwait(false);
            }
        }
    }
}
