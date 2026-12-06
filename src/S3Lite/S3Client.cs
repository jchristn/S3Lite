namespace S3Lite
{
    using System;
    using System.Net.Http;

    /// <summary>
    /// Amazon S3 storage client.
    /// Thread safety: configure the client first, then API calls may be made concurrently from any thread.
    /// Changing settings while requests are in flight is not supported.
    /// </summary>
    public class S3Client
    {
        #region Public-Members

        /// <summary>
        /// Buffer size, in bytes, used when streaming object data: reading an upload stream passed to
        /// Object.WriteAsync and copying a download in Object.GetToStreamAsync.  Default is 65536.  Minimum is 1.  Larger values reduce per-read overhead on fast links; values above about 1 MB give little benefit.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set below 1.</exception>
        public int StreamBufferSize
        {
            get
            {
                return _StreamBufferSize;
            }
            set
            {
                if (value < 1) throw new ArgumentOutOfRangeException(nameof(StreamBufferSize));
                _StreamBufferSize = value;
            }
        }

        /// <summary>
        /// Method to invoke to send log messages.
        /// </summary>
        public Action<string>? Logger { get; set; } = null;

        /// <summary>
        /// Access key, generally a base64-encoded string.
        /// When null or empty, anonymous access mode is used (no request signing).
        /// </summary>
        public string? AccessKey
        {
            get
            {
                return _AccessKey;
            }
            set
            {
                _AccessKey = value;
            }
        }

        /// <summary>
        /// Secret access key, generally a base64-encoded string.
        /// When null or empty, anonymous access mode is used (no request signing).
        /// </summary>
        public string? SecretKey
        {
            get
            {
                return _SecretKey;
            }
            set
            {
                _SecretKey = value;
            }
        }

        /// <summary>
        /// Boolean indicating whether credentials are configured.
        /// When false, anonymous access mode is used (no request signing).
        /// </summary>
        public bool HasCredentials
        {
            get
            {
                return !String.IsNullOrEmpty(_AccessKey) && !String.IsNullOrEmpty(_SecretKey);
            }
        }

        /// <summary>
        /// Signature version.  Default is version 4.
        /// </summary>
        public SignatureVersionEnum SignatureVersion
        {
            get
            {
                return _SignatureVersion;
            }
            set
            {
                _SignatureVersion = value;
            }
        }

        /// <summary>
        /// Request style.  Default is virtual hosted style.
        /// </summary>
        public RequestStyleEnum RequestStyle
        {
            get
            {
                return _RequestStyle;
            }
            set
            {
                _RequestStyle = value;
            }
        }

        /// <summary>
        /// Region used in virtual-hosted URLs and the SigV4 credential scope.  Default is us-west-1.
        /// Null or empty omits the region from URLs.
        /// </summary>
        public string Region
        {
            get
            {
                return _Region;
            }
            set
            {
                _Region = value;
            }
        }

        /// <summary>
        /// Protocol, HTTP or HTTPS.  Default is HTTPS.
        /// </summary>
        public ProtocolEnum Protocol
        {
            get
            {
                return _Protocol;
            }
            set
            {
                _Protocol = value;
            }
        }

        /// <summary>
        /// Hostname of the S3 endpoint, without protocol or port.  Default is amazonaws.com.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null or empty.</exception>
        public string Hostname
        {
            get
            {
                return _Hostname;
            }
            set
            {
                if (String.IsNullOrEmpty(value)) throw new ArgumentNullException(nameof(Hostname));
                _Hostname = value;
            }
        }

        /// <summary>
        /// Port.  Default is 443.  Minimum is 0, maximum is 65535.
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when set below 0 or above 65535.</exception>
        public int Port
        {
            get
            {
                return _Port;
            }
            set
            {
                if (value < 0 || value > 65535) throw new ArgumentOutOfRangeException(nameof(Port));
                _Port = value;
            }
        }

        /// <summary>
        /// Gateway settings used to route requests through an intermediate reverse proxy / gateway while the
        /// SigV4 signature stays bound to the upstream endpoint described by <see cref="Hostname" />. The gateway
        /// is expected to rewrite the Host header to the upstream request authority the signature was computed for
        /// (bucket-prefixed for virtual-hosted-style, the bare endpoint - including any non-standard port - for
        /// path-style) before forwarding upstream. When null, requests are sent directly to <see cref="Hostname" />.
        /// This is not a forward/HTTP (CONNECT) proxy; for that, supply an HttpClient configured with a
        /// WebProxy via <see cref="WithHttpClient" /> and leave this null.
        /// </summary>
        public GatewayConfig? Gateway
        {
            get
            {
                return _Gateway;
            }
            set
            {
                _Gateway = value;
            }
        }

        /// <summary>
        /// Service APIs.
        /// </summary>
        public ServiceApis Service { get; private set; }

        /// <summary>
        /// Bucket APIs.
        /// </summary>
        public BucketApis Bucket { get; private set; }

        /// <summary>
        /// Object APIs.
        /// </summary>
        public ObjectApis Object { get; private set; }

        /// <summary>
        /// Multipart upload APIs.
        /// </summary>
        public MultipartApis Multipart { get; private set; }

        /// <summary>
        /// Debug settings.
        /// </summary>
        public DebugSettings Debug { get; private set; } = new DebugSettings();

        /// <summary>
        /// Serialization helper.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public SerializationHelper Serializer
        {
            get
            {
                return _Serializer;
            }
            set
            {
                if (value == null) throw new ArgumentNullException(nameof(Serializer));
                _Serializer = value;
            }
        }

        /// <summary>
        /// Caller-supplied HTTP client instance.
        /// When null, RestWrapper creates and owns its own transport for each request.
        /// When non-null, the caller owns the lifetime and transport configuration.
        /// </summary>
        public HttpClient? HttpClient
        {
            get
            {
                return _HttpClient;
            }
            set
            {
                _HttpClient = value;
            }
        }

        /// <summary>
        /// Telemetry settings.  Metrics and traces are emitted on the meter and activity source named
        /// <see cref="S3LiteTelemetryNames.MeterName"/> / <see cref="S3LiteTelemetryNames.ActivitySourceName"/>
        /// and cost effectively nothing until a collector subscribes.  Cannot be null.
        /// </summary>
        /// <exception cref="ArgumentNullException">Thrown when set to null.</exception>
        public TelemetrySettings Telemetry
        {
            get
            {
                return _Telemetry;
            }
            set
            {
                if (value == null) throw new ArgumentNullException(nameof(Telemetry));
                _Telemetry = value;
            }
        }

        #endregion

        #region Private-Members

        private int _StreamBufferSize = 65536;
        private ProtocolEnum _Protocol = ProtocolEnum.Https;
        private string _Region = "us-west-1";
        private string _Hostname = "amazonaws.com";
        private int _Port = 443;
        private GatewayConfig? _Gateway = null;

        private RequestStyleEnum _RequestStyle = RequestStyleEnum.VirtualHostedStyle;
        private SignatureVersionEnum _SignatureVersion = SignatureVersionEnum.Version4;
        private string? _AccessKey = null;
        private string? _SecretKey = null;
        private HttpClient? _HttpClient = null;

        private SerializationHelper _Serializer = new SerializationHelper();
        private TelemetrySettings _Telemetry = new TelemetrySettings();

        #endregion

        #region Constructors-and-Factories

        /// <summary>
        /// Instantiate.
        /// </summary>
        public S3Client()
        {
            Urls = new S3UrlBuilder(this);
            Executor = new S3RequestExecutor(this);
            Errors = new S3ErrorBuilder(this);
            Service = new ServiceApis(this);
            Bucket = new BucketApis(this);
            Object = new ObjectApis(this);
            Multipart = new MultipartApis(this);
        }

        /// <summary>
        /// Instantiate using a caller-supplied HTTP client.
        /// The supplied client remains caller-owned and will not be disposed by S3Lite.
        /// </summary>
        /// <param name="httpClient">HTTP client instance to reuse for requests.</param>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="httpClient"/> is null.</exception>
        public S3Client(HttpClient httpClient) : this()
        {
            if (httpClient == null) throw new ArgumentNullException(nameof(httpClient));
            _HttpClient = httpClient;
        }

        #endregion

        #region Public-Methods

        /// <summary>
        /// Specify the logger method.
        /// </summary>
        /// <param name="logger">Logger method.</param>
        /// <returns>S3Client.</returns>
        public S3Client WithLogger(Action<string>? logger)
        {
            Logger = logger;
            return this;
        }

        /// <summary>
        /// Specify a caller-supplied HTTP client.
        /// Pass null to return to RestWrapper-managed transport behavior.
        /// The supplied client remains caller-owned and will not be disposed by S3Lite.
        /// </summary>
        /// <param name="httpClient">HTTP client instance, or null to clear a previously assigned client.</param>
        /// <returns>S3Client.</returns>
        public S3Client WithHttpClient(HttpClient? httpClient)
        {
            _HttpClient = httpClient;
            return this;
        }

        /// <summary>
        /// Specify the region.
        /// </summary>
        /// <param name="region">Region string.</param>
        /// <returns>S3Client.</returns>
        public S3Client WithRegion(string region)
        {
            _Region = region;
            return this;
        }

        /// <summary>
        /// Specify the access key.
        /// Pass null or empty string to use anonymous access mode.
        /// </summary>
        /// <param name="accessKey">Access key, or null for anonymous access.</param>
        /// <returns>S3Client.</returns>
        public S3Client WithAccessKey(string? accessKey)
        {
            _AccessKey = accessKey;
            return this;
        }

        /// <summary>
        /// Specify the secret key.
        /// Pass null or empty string to use anonymous access mode.
        /// </summary>
        /// <param name="secretKey">Secret key, or null for anonymous access.</param>
        /// <returns>S3Client.</returns>
        public S3Client WithSecretKey(string? secretKey)
        {
            _SecretKey = secretKey;
            return this;
        }

        /// <summary>
        /// Specify the signature version.
        /// </summary>
        /// <param name="version">Version.</param>
        /// <returns>S3Client.</returns>
        public S3Client WithSignatureVersion(SignatureVersionEnum version)
        {
            _SignatureVersion = version;
            return this;
        }

        /// <summary>
        /// Specify the request style.
        /// </summary>
        /// <param name="style">Request style.</param>
        /// <returns>S3Client.</returns>
        public S3Client WithRequestStyle(RequestStyleEnum style)
        {
            _RequestStyle = style;
            return this;
        }

        /// <summary>
        /// Specify the protocol.
        /// </summary>
        /// <param name="protocol">Protocol.</param>
        /// <returns>S3Client.</returns>
        public S3Client WithProtocol(ProtocolEnum protocol)
        {
            _Protocol = protocol;
            return this;
        }

        /// <summary>
        /// Specify the hostname.
        /// </summary>
        /// <param name="hostname">Hostname.</param>
        /// <returns>S3Client.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="hostname"/> is null or empty.</exception>
        public S3Client WithHostname(string hostname)
        {
            if (String.IsNullOrEmpty(hostname)) throw new ArgumentNullException(nameof(hostname));
            _Hostname = hostname;
            return this;
        }

        /// <summary>
        /// Specify the port.
        /// </summary>
        /// <param name="port">Port.</param>
        /// <returns>S3Client.</returns>
        /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="port"/> is below 0 or above 65535.</exception>
        public S3Client WithPort(int port)
        {
            Port = port;
            return this;
        }

        /// <summary>
        /// Specify gateway settings used to route requests through an intermediate reverse proxy / gateway
        /// while the SigV4 signature stays bound to the upstream endpoint described by <see cref="Hostname" />.
        /// The gateway is expected to rewrite the Host header to the upstream request authority the signature
        /// was computed for (bucket-prefixed for virtual-hosted-style, the bare endpoint - including any
        /// non-standard port - for path-style) before forwarding upstream. Pass null to send requests directly
        /// to <see cref="Hostname" />.
        /// This is not a forward/HTTP (CONNECT) proxy; for that, supply an HttpClient configured with a
        /// WebProxy via <see cref="WithHttpClient" /> and leave this null.
        /// </summary>
        /// <param name="gateway">Gateway settings, or null to disable gateway routing.</param>
        /// <returns>S3Client.</returns>
        public S3Client WithGateway(GatewayConfig? gateway)
        {
            _Gateway = gateway;
            return this;
        }

        /// <summary>
        /// Specify telemetry settings.
        /// </summary>
        /// <param name="telemetry">Telemetry settings.</param>
        /// <returns>S3Client.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="telemetry"/> is null.</exception>
        public S3Client WithTelemetry(TelemetrySettings telemetry)
        {
            Telemetry = telemetry;
            return this;
        }

        /// <summary>
        /// Enable signature debugging.
        /// </summary>
        /// <returns></returns>
        public S3Client EnableSignatureDebug()
        {
            Debug.Signatures = true;
            return this;
        }

        #endregion

        #region Internal-Members

        /// <summary>
        /// URL builder.
        /// </summary>
        internal S3UrlBuilder Urls { get; private set; }

        /// <summary>
        /// Request executor.
        /// </summary>
        internal S3RequestExecutor Executor { get; private set; }

        /// <summary>
        /// Error builder.
        /// </summary>
        internal S3ErrorBuilder Errors { get; private set; }

        #endregion
    }
}
