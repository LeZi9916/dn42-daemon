using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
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

    /// <summary>Verifies that the desktop client requests the v2 inventory and reads an undeclared interface.</summary>
    /// <returns>The transport verification task.</returns>
    [Fact]
    public async Task NetworkStateUsesTheV2Endpoint()
    {
        const string networkState = """
            {
              "interfaces": [
                {
                  "name": "eth0", "kind": "Physical", "exists": true, "up": true, "mtu": 1500,
                  "addresses": ["192.0.2.10/24"], "managedAddresses": []
                }
              ],
              "tunnels": [
                {
                  "name": "wg0", "kind": "WireGuard", "exists": true, "up": true,
                  "wireGuardListenPort": 51820, "wireGuardFwMark": 51820, "addresses": [], "peers": []
                }
              ]
            }
            """;
        using var ssh = new ScriptedSshConnection(request =>
            request.RequestLine.StartsWith("GET ", StringComparison.Ordinal) ? request.Json(Info) : request.Json(networkState));
        await using var client = CreateClient(ssh);
        var cancellationToken = TestContext.Current.CancellationToken;
        await client.ConnectAsync(Profile(), null, cancellationToken);

        var state = await client.GetNetworkStateAsync(cancellationToken);

        var request = Assert.Single(ssh.Requests.Skip(1));
        Assert.Equal("POST /v2/network/state HTTP/1.1", request.RequestLine);
        Assert.Equal("1", request.Headers[SshApiProtocol.NetworkDetailsHeader]);
        Assert.Equal("1", request.Headers[SshApiProtocol.NetworkWireGuardDetailsHeader]);
        Assert.Equal(51820u, Assert.Single(state.Tunnels).WireGuardFwMark);
        Assert.Equal("{}", request.Body);
        var device = Assert.Single(state.Interfaces);
        Assert.Equal("eth0", device.Name);
        Assert.True(device.Exists);
        Assert.Equal(["192.0.2.10/24"], device.Addresses);
        Assert.Empty(device.ManagedAddresses);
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

        if (Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_BIRD_QUERIES") == "1")
        {
            var status = await client.GetBirdStatusAsync(timeout.Token);
            Assert.Equal("192.0.2.42", status.Status.RouterId);
            Assert.NotNull(status.SampledAt);
            Assert.False(status.Stale);

            var protocols = await client.GetBirdProtocolsAsync(includeAll: true, "test_peer", timeout.Token);
            Assert.NotNull(protocols.SampledAt);
            Assert.Equal(64513U, Assert.Single(protocols.Protocols).NeighborAsn);
        }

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

    /// <summary>Verifies the same caller-provided ID is carried by every durable write endpoint.</summary>
    /// <param name="endpoint">The endpoint exercised by this test.</param>
    /// <returns>The transport verification task.</returns>
    [Theory]
    [InlineData("reconcile")]
    [InlineData("generations/rollback")]
    public async Task DurableWritesSendAndVerifyOperationIdentifier(string endpoint)
    {
        var operationId = Guid.NewGuid().ToString("N");
        using var ssh = new ScriptedSshConnection(request =>
        {
            if (request.RequestLine.StartsWith("GET ", StringComparison.Ordinal))
            {
                return request.Json(Info);
            }

            Assert.Equal($"POST /v2/{endpoint} HTTP/1.1", request.RequestLine);
            using var json = JsonDocument.Parse(request.Body);
            Assert.Equal(operationId, json.RootElement.GetProperty("operationId").GetString());
            return request.Json("""{"operation":{"id":"different","state":"Succeeded"}}""");
        });
        await using var client = CreateClient(ssh);
        await client.ConnectAsync(Profile(), null, CancellationToken.None);

        Func<Task> send = endpoint == "reconcile"
            ? () => client.ReconcileAsync(operationId, CancellationToken.None)
            : () => client.RollbackToGenerationAsync(2, operationId, CancellationToken.None);
        var failure = await Assert.ThrowsAsync<DaemonClientException>(send);

        Assert.Equal("operation_outcome_unknown", failure.Code);
        Assert.Equal(operationId, failure.OperationId);
        Assert.Equal(2, ssh.Requests.Count);
    }

    /// <summary>
    /// Verifies the desktop persists a receipt before sending, and resolves it after a restart only
    /// through the exact original project, node, host key and SSH account.
    /// </summary>
    /// <returns>The transport and receipt verification task.</returns>
    [Fact]
    public async Task InterruptedDesktopWriteSurvivesRestartAndRequiresOriginalTarget()
    {
        using var fixture = new TemporaryProject();
        var originalProject = Path.Combine(fixture.Root, "first");
        var activeProject = originalProject;
        var profiles = new ConnectionProfileStore(Path.Combine(fixture.Root, "local", "connections.json"), () => activeProject);
        var profile = new ConnectionProfileModel
        {
            NodeName = "demo",
            SshHost = "example.invalid",
            SshUser = "operator",
            SshHostKeyFingerprint = HostPin,
            SshPrivateKeyPath = "/unused-fixture-key"
        };
        profiles.SaveProfile(profile);

        string? submittedId = null;
        var originalScope = profiles.StorePath;
        using (var first = new ConnectionService(profiles, () => CreateClient(new ScriptedSshConnection(request =>
            {
                if (request.RequestLine.StartsWith("GET ", StringComparison.Ordinal))
                {
                    return request.Json(Info);
                }

                using var json = JsonDocument.Parse(request.Body);
                submittedId = json.RootElement.GetProperty("operationId").GetString();
                var receiptDirectory = Path.Combine(Path.GetDirectoryName(originalScope)!, "operation-recovery");
                var contents = File.ReadAllText(Assert.Single(Directory.GetFiles(receiptDirectory, "*.json")));
                Assert.Contains(submittedId!, contents, StringComparison.Ordinal);
                Assert.DoesNotContain("fixture-secret-value", contents, StringComparison.Ordinal);
                Assert.DoesNotContain(profile.SshPrivateKeyPath, contents, StringComparison.Ordinal);
                return [];
            }))))
        {
            await first.ConnectAsync(profile, null, CancellationToken.None);
            var error = await Assert.ThrowsAsync<DaemonClientException>(() =>
                first.ApplyAsync(Manifest(), CancellationToken.None));
            Assert.Equal("operation_outcome_unknown", error.Code);
            Assert.Equal(submittedId, error.OperationId);
        }

        var queryCount = 0;
        using var restored = new ConnectionService(profiles, () => CreateClient(new ScriptedSshConnection(request =>
        {
            if (request.RequestLine.StartsWith("GET ", StringComparison.Ordinal))
            {
                return request.Json(Info);
            }

            queryCount++;
            Assert.StartsWith("POST /v2/operations/get", request.RequestLine, StringComparison.Ordinal);
            using var json = JsonDocument.Parse(request.Body);
            Assert.Equal(submittedId, json.RootElement.GetProperty("operationId").GetString());
            return request.Json(JsonSerializer.Serialize(new { operation = new { id = submittedId, state = "Succeeded" } }));
        })));

        await restored.ConnectAsync(profile, null, CancellationToken.None);
        var receipt = Assert.Single(restored.GetTrackedOperations());
        Assert.Equal(TrackedOperationState.Unknown, receipt.State);
        Assert.Equal(originalScope, receipt.Target.ProjectScope);
        Assert.Equal(submittedId, receipt.OperationId);

        // Another project can use exactly the same host and node name without inheriting its receipts.
        activeProject = Path.Combine(fixture.Root, "second");
        profiles.SaveProfile(profile);
        await restored.ConnectAsync(profile, null, CancellationToken.None);
        Assert.Empty(restored.GetTrackedOperations());
        var projectMismatch = await Assert.ThrowsAsync<DaemonClientException>(() =>
            restored.QueryTrackedOperationAsync(receipt, CancellationToken.None));
        Assert.Equal("operation_target_changed", projectMismatch.Code);

        activeProject = originalProject;
        var otherAccount = profile with { SshUser = "other" };
        profiles.SaveProfile(otherAccount);
        await restored.ConnectAsync(otherAccount, null, CancellationToken.None);
        Assert.Empty(restored.GetTrackedOperations());
        var actorMismatch = await Assert.ThrowsAsync<DaemonClientException>(() =>
            restored.QueryTrackedOperationAsync(receipt, CancellationToken.None));
        Assert.Equal("operation_target_changed", actorMismatch.Code);

        var otherPinBytes = new byte[32];
        otherPinBytes[0] = 1;
        var otherPin = profile with
        {
            SshHostKeyFingerprint = "SHA256:" + Convert.ToBase64String(otherPinBytes).TrimEnd('=')
        };
        profiles.SaveProfile(otherPin);
        await restored.ConnectAsync(otherPin, null, CancellationToken.None);
        Assert.Empty(restored.GetTrackedOperations());
        Assert.Equal("operation_target_changed", (await Assert.ThrowsAsync<DaemonClientException>(() =>
            restored.QueryTrackedOperationAsync(receipt, CancellationToken.None))).Code);
        Assert.Equal(0, queryCount);

        profiles.SaveProfile(profile);
        await restored.ConnectAsync(profile, null, CancellationToken.None);
        Assert.Equal(OperationState.Succeeded,
            (await restored.QueryTrackedOperationAsync(receipt, CancellationToken.None)).State);
        Assert.Equal(1, queryCount);
        Assert.Empty(restored.GetTrackedOperations());
    }

    /// <summary>
    /// Verifies that confirm and rollback require a pending receipt from the original verified
    /// target and preserve the receipt when the server receives the action but does not reply.
    /// </summary>
    /// <param name="confirm">Whether to exercise confirmation or cancellation.</param>
    /// <returns>The transport and receipt verification task.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PendingActionIsBoundBeforeDispatchAndRemainsUnknownAfterLostReply(bool confirm)
    {
        using var fixture = new TemporaryProject();
        var profiles = new ConnectionProfileStore(Path.Combine(fixture.Root, "local", "connections.json"),
            () => fixture.Root);
        var original = new ConnectionProfileModel
        {
            NodeName = "demo",
            SshHost = "example.invalid",
            SshUser = "operator",
            SshHostKeyFingerprint = HostPin,
            SshPrivateKeyPath = "/unused-fixture-key"
        };
        var other = original with { NodeName = "other" };
        profiles.SaveProfile(original);
        profiles.SaveProfile(other);
        var operationId = Guid.NewGuid().ToString("N");
        var writes = 0;
        var action = confirm ? "confirm" : "rollback";

        using var service = new ConnectionService(profiles, () => new DaemonClient((selected, _, _) =>
        {
            return Task.FromResult<ISshApiConnection>(new ScriptedSshConnection(request =>
            {
                if (request.RequestLine.StartsWith("GET ", StringComparison.Ordinal))
                {
                    return request.Json(Info.Replace("demo", selected.NodeName, StringComparison.Ordinal));
                }

                if (request.RequestLine.StartsWith("POST /v2/state", StringComparison.Ordinal))
                {
                    return request.Json(JsonSerializer.Serialize(new
                    {
                        state = new
                        {
                            nodeName = selected.NodeName,
                            currentGenerationId = "g1",
                            pending = new { operationId, deadline = DateTimeOffset.UtcNow.AddMinutes(2), summary = "fixture" }
                        }
                    }));
                }

                Assert.Equal($"POST /v2/apply/{action} HTTP/1.1", request.RequestLine);
                var record = Assert.Single(ReadReceipts(selected.NodeName));
                Assert.Equal(TrackedOperationState.Unknown, record.State);
                Assert.Equal(action, record.Action);
                writes++;
                return [];
            }));
        }));

        await service.ConnectAsync(original, null, CancellationToken.None);
        await service.GetStateAsync(CancellationToken.None);
        var pending = Assert.Single(service.GetTrackedOperations());
        Assert.Equal(TrackedOperationState.AwaitingConfirmation, pending.State);

        await service.ConnectAsync(other, null, CancellationToken.None);
        Assert.Empty(service.GetTrackedOperations());
        Func<Task<OperationSnapshot>> send = confirm
            ? () => service.ConfirmAsync(operationId, CancellationToken.None)
            : () => service.RollbackAsync(operationId, CancellationToken.None);
        var rejected = await Assert.ThrowsAsync<DaemonClientException>(send);
        Assert.Equal("operation_target_changed", rejected.Code);
        Assert.Equal(0, writes);

        service.SetActiveNode(original.NodeName);
        var missingReply = await Assert.ThrowsAsync<DaemonClientException>(send);
        Assert.Equal("operation_outcome_unknown", missingReply.Code);
        Assert.Equal(operationId, missingReply.OperationId);
        Assert.Equal(1, writes);
        var updated = Assert.Single(service.GetTrackedOperations());
        Assert.Equal(pending.Target, updated.Target);
        Assert.Equal(TrackedOperationState.Unknown, updated.State);

        IReadOnlyList<TrackedDaemonOperation> ReadReceipts(string nodeName)
        {
            return new TrackedDaemonOperationStore().List(profiles.StorePath)
                .Where(record => record.Target.NodeName == nodeName).ToArray();
        }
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
