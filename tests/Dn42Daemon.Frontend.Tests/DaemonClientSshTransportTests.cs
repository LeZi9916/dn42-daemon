using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Exercises the real HTTP handler on private streams supplied by an SSH transport fixture.</summary>
public sealed class DaemonClientSshTransportTests
{
    /// <summary>A canonical host key fingerprint for the transport fixture.</summary>
    private const string HostPin = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    /// <summary>Provides the connected node metadata in the server's wire format.</summary>
    private const string Info =
        """{"nodeName":"demo","daemonVersion":"2.0","protocolVersion":2,"actor":"test-account","role":"Admin"}""";

    /// <summary>Verifies the private HTTP origin, version, and request and response correlation.</summary>
    /// <returns>The transport verification task.</returns>
    [Fact]
    public async Task ConnectConfirmsNodeAndUsesPrivateHttp11Channels()
    {
        using var ssh = new ScriptedSshConnection(request => request.Json(Info));
        await using var client = CreateClient(ssh);

        var info = await client.ConnectAsync(Profile(), null, CancellationToken.None);

        Assert.Equal("demo", info.NodeName);
        Assert.Equal(TrustRole.Admin, info.Role);
        Assert.True(client.IsConnected);
        Assert.Equal(HostPin, client.NodeFingerprint);
        var request = Assert.Single(ssh.Requests);
        Assert.Equal("GET /v2/info HTTP/1.1", request.RequestLine);
        Assert.Equal("dn42-api.invalid", request.Headers["Host"]);
        Assert.Equal("close", request.Headers["Connection"]);
        Assert.True(Guid.TryParseExact(request.Headers[SshApiProtocol.RequestIdHeader], "N", out _));
        Assert.False(request.Headers.ContainsKey("Authorization"));
        Assert.False(request.Headers.ContainsKey("Cookie"));
    }

    /// <summary>Verifies that invalid pins are rejected before opening a channel.</summary>
    /// <param name="pin">An incorrectly formatted fingerprint.</param>
    /// <returns>The transport verification task.</returns>
    [Theory]
    [InlineData("")]
    [InlineData("sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=")]
    [InlineData("SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAB")]
    public async Task InvalidHostKeyPinFailsBeforeNetworkSetup(string pin)
    {
        using var ssh = new ScriptedSshConnection(request => request.Json(Info));
        await using var client = CreateClient(ssh);
        var profile = new ClientConnectionProfile
        {
            NodeName = "demo",
            SshHost = "example.invalid",
            SshUser = "operator",
            SshHostKeyFingerprint = pin,
            SshIdentityFile = "/unused-fixture-key"
        };

        var error = await Assert.ThrowsAsync<DaemonClientException>(() => client.ConnectAsync(profile, null, CancellationToken.None));

        Assert.Equal("invalid_ssh_fingerprint", error.Code);
        Assert.Empty(ssh.Requests);
    }

    /// <summary>Verifies that unrelated, legacy, or uncorrelated metadata cannot publish a connection.</summary>
    /// <param name="problem">The server metadata fault to simulate.</param>
    /// <param name="expectedCode">The resulting client error code.</param>
    /// <returns>The transport verification task.</returns>
    [Theory]
    [InlineData("node", "node_mismatch")]
    [InlineData("version", "protocol_mismatch")]
    [InlineData("request_id", "invalid_response")]
    public async Task InvalidDaemonIdentityClosesTheConnection(string problem, string expectedCode)
    {
        using var ssh = new ScriptedSshConnection(request => problem switch
        {
            "node" => request.Json(Info.Replace("demo", "other", StringComparison.Ordinal)),
            "version" => request.Json(Info.Replace("protocolVersion\":2", "protocolVersion\":1", StringComparison.Ordinal)),
            _ => request.Json(Info, requestId: "a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0")
        });
        await using var client = CreateClient(ssh);

        var error = await Assert.ThrowsAsync<DaemonClientException>(() => client.ConnectAsync(Profile(), null, CancellationToken.None));

        Assert.Equal(expectedCode, error.Code);
        Assert.False(client.IsConnected);
        Assert.False(ssh.IsConnected);
        Assert.Single(ssh.Requests);
    }

    /// <summary>Verifies that preflight requests use a secret-free manifest without changing the caller's apply data.</summary>
    /// <returns>The transport verification task.</returns>
    [Fact]
    public async Task PreflightRetainsDescriptorsAndOmitsSecretValues()
    {
        using var ssh = new ScriptedSshConnection(request =>
        {
            if (request.RequestLine.StartsWith("GET ", StringComparison.Ordinal))
            {
                return request.Json(Info);
            }

            return request.Json(request.Error("fixture_error"), status: "400 Bad Request");
        });
        await using var client = CreateClient(ssh);
        await client.ConnectAsync(Profile(), null, CancellationToken.None);
        var manifest = Manifest();

        var plan = await Assert.ThrowsAsync<DaemonClientException>(() => client.PlanAsync(manifest, CancellationToken.None));
        var validation = await Assert.ThrowsAsync<DaemonClientException>(() => client.ValidateAsync(manifest, CancellationToken.None));

        Assert.Equal("fixture_error", plan.Code);
        Assert.Equal("fixture_error", validation.Code);
        Assert.Equal("fixture-secret-value", manifest.SecretValues["vpn"]);
        Assert.Equal(["POST /v2/plan HTTP/1.1", "POST /v2/validate HTTP/1.1"],
            ssh.Requests.Skip(1).Select(static request => request.RequestLine));
        foreach (var request in ssh.Requests.Skip(1))
        {
            using var json = JsonDocument.Parse(request.Body);
            var wireManifest = json.RootElement.GetProperty("manifest");
            Assert.Empty(wireManifest.GetProperty("secretValues").EnumerateObject());
            var descriptor = Assert.Single(wireManifest.GetProperty("resources").GetProperty("secrets").EnumerateArray());
            Assert.Equal("vpn", descriptor.GetProperty("id").GetString());
            Assert.DoesNotContain("fixture-secret-value", request.Body, StringComparison.Ordinal);
        }
    }

    /// <summary>Verifies that a manifest for a different node cannot transmit credentials to the connected host.</summary>
    /// <returns>The transport verification task.</returns>
    [Fact]
    public async Task WrongManifestTargetNeverOpensAChannel()
    {
        using var ssh = new ScriptedSshConnection(request => request.Json(Info));
        await using var client = CreateClient(ssh);
        await client.ConnectAsync(Profile(), null, CancellationToken.None);

        var error = await Assert.ThrowsAsync<DaemonClientException>(() =>
            client.ApplyAsync(Manifest("wrong-node"), CancellationToken.None));

        Assert.Equal("node_mismatch", error.Code);
        Assert.Equal(1, ssh.OpenedChannels);
    }

    /// <summary>Verifies that an interrupted apply exposes the caller operation identifier and sends no repeat request.</summary>
    /// <returns>The transport verification task.</returns>
    [Fact]
    public async Task InterruptedApplyKeepsOperationIdAndDoesNotRetry()
    {
        using var ssh = new ScriptedSshConnection(request =>
            request.RequestLine.StartsWith("GET ", StringComparison.Ordinal) ? request.Json(Info) : []);
        await using var client = CreateClient(ssh);
        await client.ConnectAsync(Profile(), null, CancellationToken.None);
        var operationId = Guid.NewGuid().ToString("N");

        var error = await Assert.ThrowsAsync<DaemonClientException>(() =>
            client.ApplyAsync(Manifest(), operationId, CancellationToken.None));

        Assert.Equal("operation_outcome_unknown", error.Code);
        Assert.Equal(operationId, error.OperationId);
        Assert.Equal(2, ssh.OpenedChannels);
        var applyRequest = Assert.Single(ssh.Requests.Skip(1));
        Assert.Equal("POST /v2/apply HTTP/1.1", applyRequest.RequestLine);
        using var json = JsonDocument.Parse(applyRequest.Body);
        Assert.Equal(operationId, json.RootElement.GetProperty("operationId").GetString());
        Assert.Equal("fixture-secret-value",
            json.RootElement.GetProperty("manifest").GetProperty("secretValues").GetProperty("vpn").GetString());
    }

    /// <summary>Verifies that an HTTP redirect never opens a second channel or changes the private origin.</summary>
    /// <returns>The transport verification task.</returns>
    [Fact]
    public async Task RedirectDoesNotOpenAnotherChannel()
    {
        using var ssh = new ScriptedSshConnection(request => request.Json(
            request.Error("redirect"), status: "307 Temporary Redirect",
            extraHeaders: "Location: http://elsewhere.invalid/v2/info\r\n"));
        await using var client = CreateClient(ssh);

        var error = await Assert.ThrowsAsync<DaemonClientException>(() => client.ConnectAsync(Profile(), null, CancellationToken.None));

        Assert.Equal("redirect", error.Code);
        Assert.Equal(1, ssh.OpenedChannels);
    }

    /// <summary>Verifies that a declared response beyond the byte limit is rejected before reading its body.</summary>
    /// <returns>The transport verification task.</returns>
    [Fact]
    public async Task OversizedResponseDoesNotPublishAConnection()
    {
        using var ssh = new ScriptedSshConnection(request =>
            request.Json("{}", declaredLength: SshApiProtocol.MaxResponseBytes + 1L));
        await using var client = CreateClient(ssh);

        var error = await Assert.ThrowsAsync<DaemonClientException>(() => client.ConnectAsync(Profile(), null, CancellationToken.None));

        Assert.Equal("invalid_response", error.Code);
        Assert.Contains("size limit", error.Message, StringComparison.Ordinal);
        Assert.False(client.IsConnected);
    }

    /// <summary>Gets whether the Linux AOT and real sshd smoke fixture has supplied its connection settings.</summary>
    public static bool IsRealSshFixtureConfigured
    {
        get
        {
            return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_PUBLIC_PIN"));
        }
    }

    /// <summary>Verifies the in-process SSH client against the installed forced command and API socket.</summary>
    /// <returns>The real SSH smoke test task.</returns>
    [Fact(Skip = "Requires the Linux AOT OpenSSH fixture.", SkipUnless = nameof(IsRealSshFixtureConfigured))]
    public async Task ManagedSshAgainstOpenSsh()
    {
        var hostPin = Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_PUBLIC_PIN")!;
        var sshUser = Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_USER")!;
        var keyPath = Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_KEY")!;
        var port = int.Parse(Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_PORT")!, System.Globalization.CultureInfo.InvariantCulture);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = new DaemonClient();

        var info = await client.ConnectAsync(new ClientConnectionProfile
        {
            NodeName = "ci-ssh",
            SshHost = "127.0.0.1",
            SshUser = sshUser,
            SshPort = port,
            SshHostKeyFingerprint = hostPin,
            SshIdentityFile = keyPath
        }, null, timeout.Token);

        Assert.Equal(TrustRole.ReadOnly, info.Role);
        Assert.Equal("ssh:" + sshUser, info.Actor);
        Assert.Equal("ok", (await client.GetHealthAsync(timeout.Token)).Status);
        await client.GetStateAsync(timeout.Token);

        var failure = await Assert.ThrowsAsync<DaemonClientException>(() => client.ValidateAsync(Manifest("ci-ssh"), timeout.Token));
        Assert.Equal("forbidden", failure.Code);

        await using var untrusted = new DaemonClient();
        var mismatch = await Assert.ThrowsAsync<DaemonClientException>(() => untrusted.ConnectAsync(new ClientConnectionProfile
        {
            NodeName = "ci-ssh",
            SshHost = "127.0.0.1",
            SshUser = sshUser,
            SshPort = port,
            SshHostKeyFingerprint = HostPin,
            SshIdentityFile = keyPath
        }, null, timeout.Token));
        Assert.Equal("ssh_host_key_mismatch", mismatch.Code);
        Assert.False(untrusted.IsConnected);
    }

    /// <summary>Creates a test client bound to a caller-owned stream fixture.</summary>
    /// <param name="ssh">The fixture standing in for authenticated SSH.</param>
    /// <returns>A daemon client using the real HTTP handler.</returns>
    private static DaemonClient CreateClient(ScriptedSshConnection ssh)
    {
        return new DaemonClient((_, _, _) => Task.FromResult<ISshApiConnection>(ssh));
    }

    /// <summary>Creates a local SSH connection configuration used only by the fixture.</summary>
    /// <returns>A valid connection profile.</returns>
    private static ClientConnectionProfile Profile()
    {
        return new ClientConnectionProfile
        {
            NodeName = "demo",
            SshHost = "example.invalid",
            SshUser = "operator",
            SshHostKeyFingerprint = HostPin,
            SshIdentityFile = "/unused-fixture-key"
        };
    }

    /// <summary>Creates a manifest with a representative local secret update.</summary>
    /// <param name="nodeName">The node the desired state targets.</param>
    /// <returns>The desired test state.</returns>
    private static ApplyManifest Manifest(string nodeName = "demo")
    {
        return new ApplyManifest
        {
            NodeName = nodeName,
            RequestId = Guid.NewGuid().ToString("N"),
            Resources = new DesiredResources
            {
                Secrets = [new SecretDescriptor { Id = "vpn", Label = "VPN fixture", Sha256 = new string('a', 64) }]
            },
            SecretValues = new Dictionary<string, string> { ["vpn"] = "fixture-secret-value" }
        };
    }

    /// <summary>Captures the HTTP request transferred on a single scripted SSH channel.</summary>
    /// <param name="RequestLine">The raw method, path and HTTP version.</param>
    /// <param name="Headers">The case-insensitive request headers.</param>
    /// <param name="Body">The text request body.</param>
    private sealed record WireRequest(string RequestLine, Dictionary<string, string> Headers, string Body)
    {
        /// <summary>Builds a correlated HTTP response with a JSON body.</summary>
        /// <param name="body">The JSON payload to return.</param>
        /// <param name="status">The HTTP status and reason phrase.</param>
        /// <param name="extraHeaders">Optional additional HTTP headers.</param>
        /// <param name="requestId">An optional override for the echoed request identifier.</param>
        /// <param name="declaredLength">An optional override for the declared body byte count.</param>
        /// <returns>The unencrypted bytes that SSH would carry.</returns>
        public byte[] Json(
            string body,
            string status = "200 OK",
            string extraHeaders = "",
            string? requestId = null,
            long? declaredLength = null)
        {
            requestId ??= Headers[SshApiProtocol.RequestIdHeader];
            declaredLength ??= Encoding.UTF8.GetByteCount(body);
            var headers = $"HTTP/1.1 {status}\r\nConnection: close\r\nContent-Type: application/json\r\n" +
                          $"Content-Length: {declaredLength}\r\n{SshApiProtocol.RequestIdHeader}: {requestId}\r\n" +
                          extraHeaders + "\r\n";
            return Encoding.UTF8.GetBytes(headers + body);
        }

        /// <summary>Builds a correlated API error payload for the test peer.</summary>
        /// <param name="code">The error code to report.</param>
        /// <returns>The serialized API error.</returns>
        public string Error(string code)
        {
            return JsonSerializer.Serialize(new { code, message = "fixture", requestId = Headers[SshApiProtocol.RequestIdHeader] });
        }
    }

    /// <summary>Represents an authenticated SSH connection that supplies inspectable private byte streams.</summary>
    private sealed class ScriptedSshConnection : ISshApiConnection
    {
        /// <summary>The response function shared across all scripted channels.</summary>
        private readonly Func<WireRequest, byte[]> _reply;

        /// <summary>Initializes the transport fixture.</summary>
        /// <param name="reply">The response function.</param>
        public ScriptedSshConnection(Func<WireRequest, byte[]> reply)
        {
            _reply = reply;
        }

        /// <inheritdoc/>
        public bool IsConnected { get; private set; } = true;

        /// <summary>Gets the number of attempted commands for HTTP exchanges.</summary>
        public int OpenedChannels { get; private set; }

        /// <summary>Gets the requests seen by the test peer.</summary>
        public List<WireRequest> Requests { get; } = [];

        /// <inheritdoc/>
        public ValueTask<Stream> OpenStreamAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OpenedChannels++;
            return ValueTask.FromResult<Stream>(new ScriptedChannel(request =>
            {
                Requests.Add(request);
                return _reply(request);
            }));
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            IsConnected = false;
        }
    }

    /// <summary>Implements the test-side SSH command's paired byte streams.</summary>
    private sealed class ScriptedChannel : Stream
    {
        /// <summary>Stores bytes written by the HTTP client.</summary>
        private readonly MemoryStream _sent = new();

        /// <summary>Creates a response for the first read.</summary>
        private readonly Func<WireRequest, byte[]> _reply;

        /// <summary>The scripted response stream.</summary>
        private MemoryStream? _received;

        /// <summary>Initializes a channel.</summary>
        /// <param name="reply">Creates the channel response.</param>
        public ScriptedChannel(Func<WireRequest, byte[]> reply)
        {
            _reply = reply;
        }

        /// <inheritdoc/>
        public override bool CanRead
        {
            get
            {
                return true;
            }
        }

        /// <inheritdoc/>
        public override bool CanSeek
        {
            get
            {
                return false;
            }
        }

        /// <inheritdoc/>
        public override bool CanWrite
        {
            get
            {
                return true;
            }
        }

        /// <inheritdoc/>
        public override long Length
        {
            get
            {
                throw new NotSupportedException();
            }
        }

        /// <inheritdoc/>
        public override long Position
        {
            get
            {
                throw new NotSupportedException();
            }
            set
            {
                throw new NotSupportedException();
            }
        }

        /// <inheritdoc/>
        public override int Read(byte[] buffer, int offset, int count)
        {
            _received ??= new MemoryStream(_reply(ReadRequest()));
            return _received.Read(buffer, offset, count);
        }

        /// <inheritdoc/>
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            _received ??= new MemoryStream(_reply(ReadRequest()));
            return _received.ReadAsync(buffer, cancellationToken);
        }

        /// <inheritdoc/>
        public override void Write(byte[] buffer, int offset, int count)
        {
            _sent.Write(buffer, offset, count);
        }

        /// <inheritdoc/>
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            return _sent.WriteAsync(buffer, cancellationToken);
        }

        /// <inheritdoc/>
        public override void Flush()
        {
        }

        /// <inheritdoc/>
        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc/>
        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _sent.Dispose();
                _received?.Dispose();
            }

            base.Dispose(disposing);
        }

        /// <summary>Decodes the raw HTTP request captured by the test channel.</summary>
        /// <returns>The request seen by the test peer.</returns>
        private WireRequest ReadRequest()
        {
            var text = Encoding.UTF8.GetString(_sent.ToArray());
            var split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            var lines = text[..split].Split("\r\n", StringSplitOptions.None);
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                var delimiter = line.IndexOf(':');
                headers.Add(line[..delimiter], line[(delimiter + 1)..].Trim());
            }

            return new WireRequest(lines[0], headers, text[(split + 4)..]);
        }
    }
}
