namespace Test.Shared
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using System.Threading.Tasks;
    using S3Lite;

    /// <summary>
    /// MinIO in a throwaway container.  Docker Hub minio/minio and quay.io no longer publish images, so the default is
    /// the community build pgsty/minio; override with --minio-image.
    /// </summary>
    public sealed class S3LiteDockerMinio : IS3LiteDockerServer
    {
        /// <summary>
        /// Default image.
        /// </summary>
        public const string DefaultImage = "pgsty/minio:RELEASE.2026-08-04T00-00-00Z";

        private const string _AccessKey = "s3liteadmin";
        private const string _SecretKey = "s3litesecret123";
        private const string _Bucket = "s3lite-test";
        private const string _Region = "us-east-1";

        private readonly string _ContainerName = "s3lite-minio-" + Guid.NewGuid().ToString("N").Substring(0, 8);

        /// <inheritdoc />
        public string Name
        {
            get
            {
                return "minio";
            }
        }

        /// <inheritdoc />
        public string Image { get; }

        /// <summary>
        /// Instantiate.
        /// </summary>
        /// <param name="image">Image, or null for <see cref="DefaultImage"/>.</param>
        public S3LiteDockerMinio(string? image = null)
        {
            Image = String.IsNullOrEmpty(image) ? DefaultImage : image;
        }

        /// <inheritdoc />
        public async Task<S3LiteTestSettings> StartAsync(CancellationToken cancellationToken)
        {
            int port = S3LiteTestHelpers.GetUnusedPort();

            await S3LiteDocker.StartContainerAsync(
                _ContainerName,
                new List<string>
                {
                    "-p", "127.0.0.1:" + port + ":9000",
                    "-e", "MINIO_ROOT_USER=" + _AccessKey,
                    "-e", "MINIO_ROOT_PASSWORD=" + _SecretKey,
                    Image, "server", "/data"
                },
                cancellationToken).ConfigureAwait(false);

            await S3LiteDocker.WaitForHttpAsync("http://127.0.0.1:" + port + "/minio/health/live", TimeSpan.FromSeconds(60), cancellationToken).ConfigureAwait(false);

            await S3LiteDocker.RunCheckedAsync(
                new[]
                {
                    "exec", _ContainerName, "sh", "-c",
                    "mc alias set local http://127.0.0.1:9000 " + _AccessKey + " " + _SecretKey + " >/dev/null && mc mb local/" + _Bucket
                },
                cancellationToken).ConfigureAwait(false);

            S3LiteTestSettings settings = new S3LiteTestSettings();
            settings.Endpoint = "127.0.0.1";
            settings.Port = port;
            settings.Region = _Region;
            settings.Protocol = ProtocolEnum.Http;
            settings.RequestStyle = RequestStyleEnum.PathStyle;
            settings.AccessKey = _AccessKey;
            settings.SecretKey = _SecretKey;
            settings.Bucket = _Bucket;
            return settings;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            await S3LiteDocker.RemoveContainerAsync(_ContainerName).ConfigureAwait(false);
        }
    }
}
