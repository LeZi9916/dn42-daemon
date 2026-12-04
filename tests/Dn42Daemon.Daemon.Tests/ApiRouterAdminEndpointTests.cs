using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Api;
using Dn42Daemon.Daemon.Apply;
using Dn42Daemon.Daemon.Bird;
using Dn42Daemon.Daemon.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>Tests authorization and request handling for the SSH-only management API.</summary>
public sealed class ApiRouterAdminEndpointTests
{
    /// <summary>Checks that only verified Unix peer credentials can grant API access.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1002)]
    public async Task MissingOrUnknownPeerIsDenied(int? uid)
    {
        await using var harness = new Harness();
        var request = Harness.CreateRequest("/v2/info", uid: uid, method: HttpMethods.Get);
        request.Request.Headers["X-Dn42-Session"] = "legacy-session";
        request.Request.Headers["X-Dn42-User"] = "admin";

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status403Forbidden, request.Response.StatusCode);
    }

    /// <summary>Checks kernel interface discovery before and after the first apply.</summary>
    /// <param name="hasAppliedState">Whether to seed stored interface declarations.</param>
    /// <returns>The asynchronous endpoint test.</returns>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NetworkStateIncludesDeviceInterfaces(bool hasAppliedState)
    {
        var runner = new InterfaceInventoryProcessRunner();
        await using var harness = new Harness(
            runner: runner,
            tools: new ToolOptions { IpBinary = InterfaceInventoryProcessRunner.Executable });
        if (hasAppliedState)
        {
            harness.State.SaveState(new StateSnapshot
            {
                NodeName = "cn1",
                CurrentGeneration = 1,
                CurrentGenerationId = "generation",
                Resources = new DesiredResources
                {
                    Interfaces =
                    [
                        new InterfaceDesired
                        {
                            Id = "wan",
                            Name = "eth0",
                            Kind = InterfaceKind.Physical,
                            Addresses = [new InterfaceAddress { Cidr = "192.0.2.10/24" }]
                        },
                        new InterfaceDesired { Id = "anycast", Name = "anycast0", Kind = InterfaceKind.Anycast },
                        new InterfaceDesired { Id = "missing", Name = "missing0", Kind = InterfaceKind.Dummy }
                    ]
                }
            });
        }

        var request = Harness.CreateRequest("/v2/network/state", new StateRequest());
        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);
        request.Response.Body.Position = 0;
        var network = await JsonSerializer.DeserializeAsync(
            request.Response.Body, Dn42JsonContext.Default.NetworkStateResponse, TestContext.Current.CancellationToken);
        Assert.NotNull(network);
        Assert.Equal(1, runner.Calls);
        Assert.Empty(network.Tunnels);

        var devices = network.Interfaces.ToDictionary(static item => item.Name, StringComparer.Ordinal);
        Assert.Equal(hasAppliedState ? 4 : 3, devices.Count);

        var ethernet = devices["eth0"];
        Assert.True(ethernet.Exists);
        Assert.True(ethernet.Up);
        Assert.Equal(InterfaceKind.Physical, ethernet.Kind);
        Assert.Equal(1500, ethernet.Mtu);
        Assert.Equal(["192.0.2.10/24", "2001:db8::10/64", "fe80::10/64"], ethernet.Addresses);

        var anycast = devices["anycast0"];
        Assert.True(anycast.Exists);
        Assert.False(anycast.Up);
        Assert.Equal(InterfaceKind.Dummy, devices["dummy0"].Kind);
        Assert.Equal(["192.0.2.12/32"], devices["dummy0"].Addresses);
        Assert.Empty(devices["dummy0"].ManagedAddresses);

        if (hasAppliedState)
        {
            Assert.Equal(["192.0.2.10/24"], ethernet.ManagedAddresses);
            Assert.Equal(InterfaceKind.Anycast, anycast.Kind);
            Assert.Equal(["192.0.2.11/32"], anycast.ManagedAddresses);
            Assert.False(devices["missing0"].Exists);
            Assert.Equal(InterfaceKind.Dummy, devices["missing0"].Kind);
        }
        else
        {
            Assert.Empty(ethernet.ManagedAddresses);
            Assert.Equal(InterfaceKind.Dummy, anycast.Kind);
            Assert.Empty(anycast.ManagedAddresses);
        }
    }

    /// <summary>Verifies discovery, secret redaction, and the original strict client response.</summary>
    /// <returns>The asynchronous endpoint test.</returns>
    [Fact]
    public async Task NetworkDetailsDiscoverExistingTunnelsWithoutChangingTheLegacyResponse()
    {
        await using var harness = new Harness("ReadOnly", runner: new TunnelInventoryProcessRunner());
        harness.State.SaveState(new StateSnapshot
        {
            NodeName = "cn1",
            CurrentGeneration = 1,
            CurrentGenerationId = "generation",
            Resources = new DesiredResources
            {
                Tunnels =
                [
                    new TunnelDesired { Id = "managed", Name = "wg0", Kind = TunnelKind.WireGuard, DesiredState = DesiredPresence.Up },
                    new TunnelDesired { Id = "missing", Name = "missing0", Kind = TunnelKind.Gre, DesiredState = DesiredPresence.Up }
                ]
            }
        });

        var legacyRequest = Harness.CreateRequest("/v2/network/state", new StateRequest());
        await harness.Router.HandleAsync(legacyRequest);
        Assert.Equal(StatusCodes.Status200OK, legacyRequest.Response.StatusCode);
        legacyRequest.Response.Body.Position = 0;
        using (var response = await JsonDocument.ParseAsync(legacyRequest.Response.Body))
        {
            var legacy = response.RootElement;
            Assert.Equal(2, legacy.GetProperty("tunnels").GetArrayLength());
            var wg = legacy.GetProperty("tunnels")[0];
            Assert.Equal("wg0", wg.GetProperty("name").GetString());
            Assert.False(wg.TryGetProperty("wireGuardListenPort", out _));
            Assert.False(wg.TryGetProperty("wireGuardFwMark", out _));
            Assert.False(wg.TryGetProperty("hasUnsupportedOptions", out _));
            Assert.False(wg.GetProperty("peers")[0].TryGetProperty("hasPresharedKey", out _));
            Assert.False(legacy.GetProperty("interfaces")[0].TryGetProperty("linkKind", out _));
        }

        var previousClient = Harness.CreateRequest("/v2/network/state", new StateRequest());
        previousClient.Request.Headers[SshApiProtocol.NetworkDetailsHeader] = "1";
        await harness.Router.HandleAsync(previousClient);
        Assert.Equal(StatusCodes.Status200OK, previousClient.Response.StatusCode);
        previousClient.Response.Body.Position = 0;
        using (var response = await JsonDocument.ParseAsync(previousClient.Response.Body))
        {
            var wg = response.RootElement.GetProperty("tunnels").EnumerateArray()
                .Single(static tunnel => tunnel.GetProperty("name").GetString() == "wg0");
            Assert.False(wg.TryGetProperty("wireGuardFwMark", out _));
            Assert.True(wg.GetProperty("hasUnsupportedOptions").GetBoolean());
        }

        var request = Harness.CreateRequest("/v2/network/state", new StateRequest());
        request.Request.Headers[SshApiProtocol.NetworkDetailsHeader] = "1";
        request.Request.Headers[SshApiProtocol.NetworkWireGuardDetailsHeader] = "1";
        await harness.Router.HandleAsync(request);
        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);
        request.Response.Body.Position = 0;
        using (var reader = new StreamReader(request.Response.Body, leaveOpen: true))
        {
            var json = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
            Assert.DoesNotContain("test-private-key", json, StringComparison.Ordinal);
            Assert.DoesNotContain("test-peer-psk", json, StringComparison.Ordinal);
        }

        request.Response.Body.Position = 0;
        var inventory = await JsonSerializer.DeserializeAsync(
            request.Response.Body, Dn42JsonContext.Default.NetworkStateResponse, TestContext.Current.CancellationToken);
        Assert.NotNull(inventory);
        var devices = inventory.Interfaces.ToDictionary(static device => device.Name, StringComparer.Ordinal);
        Assert.Equal("wireguard", devices["wg0"].LinkKind);
        Assert.Equal("UP", devices["wg0"].OperationalState);
        Assert.True(devices["missing0"].Exists);
        Assert.Equal("dummy", devices["missing0"].LinkKind);

        var tunnels = inventory.Tunnels.ToDictionary(static tunnel => tunnel.Name, StringComparer.Ordinal);
        Assert.Equal(4, tunnels.Count);
        Assert.False(tunnels["missing0"].Exists);
        var wireGuard = tunnels["wg0"];
        Assert.Equal(51820, wireGuard.WireGuardListenPort);
        Assert.Equal(0xca6cu, wireGuard.WireGuardFwMark);
        Assert.False(wireGuard.HasUnsupportedOptions);
        Assert.Equal("test-public-key", wireGuard.WireGuardPublicKey);
        var peer = Assert.Single(wireGuard.Peers);
        Assert.True(peer.HasPresharedKey);
        Assert.Equal(25, peer.PersistentKeepalive);
        Assert.Equal(12, peer.TransferRx);
        Assert.Equal(34, peer.TransferTx);
        Assert.Equal(["fd00::/8"], peer.AllowedIps);

        var gre = tunnels["gre1"];
        Assert.Equal(TunnelKind.Gre, gre.Kind);
        Assert.Equal("192.0.2.1", gre.LocalEndpoint);
        Assert.Equal("192.0.2.2", gre.RemoteEndpoint);
        Assert.Equal("eth0", gre.UnderlayInterface);
        Assert.Equal(64, gre.Ttl);
        Assert.Equal(42u, gre.GreKey);
        Assert.False(gre.HasUnsupportedOptions);

        var ipip = tunnels["tunl1"];
        Assert.Equal(TunnelKind.IpIp, ipip.Kind);
        Assert.Equal("198.51.100.1", ipip.LocalEndpoint);
        Assert.Equal("198.51.100.2", ipip.RemoteEndpoint);
        Assert.Null(ipip.Ttl);
        Assert.True(ipip.HasUnsupportedOptions);
    }

    /// <summary>Checks both authorized roles and strict older clients against the BIRD snapshot endpoints.</summary>
    /// <param name="role">Authorized SSH role receiving the API responses.</param>
    /// <returns>The asynchronous test.</returns>
    [Theory(Skip = "The fixture requires Linux or macOS Unix sockets.", SkipUnless = nameof(BirdLookingGlassTests.SupportsUnixSockets),
        SkipType = typeof(BirdLookingGlassTests))]
    [InlineData("ReadOnly")]
    [InlineData("Admin")]
    public async Task AuthorizedBirdReadsShareOneSnapshotAndPreserveTheOldJsonShape(string role)
    {
        using var test = BirdLookingGlassTests.TestDeadline();
        using var server = new BirdTestSocket();
        await using var harness = new Harness(role, birdOptions: new BirdOptions { Enabled = false, QuerySocketPath = server.Path });

        var cold = Harness.CreateRequest("/v2/bird/status", new BirdStatusRequest());
        await harness.Router.HandleAsync(cold);
        Assert.Equal(503, cold.Response.StatusCode);
        var denied = Harness.CreateRequest("/v2/bird/protocols", new BirdProtocolsRequest(), uid: 1002);
        denied.Request.Headers[SshApiProtocol.BirdDetailsHeader] = "1";
        await harness.Router.HandleAsync(denied);
        Assert.Equal(403, denied.Response.StatusCode);
        Assert.False(server.HasPendingConnection);

        harness.LookingGlass.Start();
        using var collector = await server.AcceptAsync(test.Token);
        await BirdLookingGlassTests.AuthorizeAsync(collector, test.Token);
        await BirdLookingGlassTests.SupplySnapshotAsync(collector, "192.0.2.10", test.Token);
        while (!SnapshotAvailable(harness.LookingGlass))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(10), test.Token);
        }

        var status = Harness.CreateRequest("/v2/bird/status", new BirdStatusRequest());
        var protocols = Harness.CreateRequest("/v2/bird/protocols",
            new BirdProtocolsRequest { ProtocolName = "test_peer", IncludeAll = true });
        var raw = Harness.CreateRequest("/v2/bird/raw",
            new BirdRawRequest { Command = BirdCommandKind.ProtocolDetail, Argument = "test_peer" });
        var legacy = Harness.CreateRequest("/v2/bird/protocols", new BirdProtocolsRequest { IncludeAll = true });
        status.Request.Headers[SshApiProtocol.BirdDetailsHeader] = "1";
        protocols.Request.Headers[SshApiProtocol.BirdDetailsHeader] = "1";
        raw.Request.Headers[SshApiProtocol.BirdDetailsHeader] = "1";

        await Task.WhenAll(harness.Router.HandleAsync(status), harness.Router.HandleAsync(protocols),
            harness.Router.HandleAsync(raw), harness.Router.HandleAsync(legacy)).WaitAsync(test.Token);

        using var statusJson = ReadResponse(status);
        using var protocolJson = ReadResponse(protocols);
        using var rawJson = ReadResponse(raw);
        using var legacyJson = ReadResponse(legacy);
        var sample = statusJson.RootElement.GetProperty("sampledAt").GetDateTimeOffset();
        Assert.Equal(TimeSpan.Zero, sample.Offset);
        Assert.Equal(sample, protocolJson.RootElement.GetProperty("sampledAt").GetDateTimeOffset());
        Assert.Equal(sample, rawJson.RootElement.GetProperty("sampledAt").GetDateTimeOffset());
        Assert.False(rawJson.RootElement.GetProperty("stale").GetBoolean());
        var peer = Assert.Single(protocolJson.RootElement.GetProperty("protocols").EnumerateArray());
        Assert.Equal("fe80::1%wg0", peer.GetProperty("neighborAddress").GetString());
        Assert.Equal(4242421234U, peer.GetProperty("neighborAsn").GetUInt32());
        Assert.Equal("Established", peer.GetProperty("bgpState").GetString());
        Assert.Equal("Established", peer.GetProperty("info").GetString());
        Assert.DoesNotContain("device1", rawJson.RootElement.GetProperty("raw").GetString(), StringComparison.Ordinal);
        Assert.False(legacyJson.RootElement.TryGetProperty("sampledAt", out _));
        Assert.False(legacyJson.RootElement.GetProperty("protocols")[0].TryGetProperty("neighborAsn", out _));
        Assert.False(collector.HasInput);
        Assert.False(server.HasPendingConnection);
    }

    /// <summary>Verifies that a busy live query gives HTTP 429 without blocking the collector.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact(Skip = "The fixture requires Linux or macOS Unix sockets.", SkipUnless = nameof(BirdLookingGlassTests.SupportsUnixSockets),
        SkipType = typeof(BirdLookingGlassTests))]
    public async Task SlowRouteQueryDoesNotBlockTheCollector()
    {
        using var test = BirdLookingGlassTests.TestDeadline();
        using var server = new BirdTestSocket();
        await using var harness = new Harness(birdOptions: new BirdOptions { Enabled = false, QuerySocketPath = server.Path });
        var route = Harness.CreateRequest("/v2/bird/routes", new BirdRoutesRequest());
        var pending = harness.Router.HandleAsync(route);
        using var live = await server.AcceptAsync(test.Token);
        await BirdLookingGlassTests.AuthorizeAsync(live, test.Token);
        Assert.Equal("show route table 'master4' all", await live.ReadAsync(test.Token));

        var busy = Harness.CreateRequest("/v2/bird/routes", new BirdRoutesRequest());
        await harness.Router.HandleAsync(busy);
        Assert.Equal(429, busy.Response.StatusCode);

        var refresh = harness.LookingGlass.RefreshAsync(test.Token);
        using var collector = await server.AcceptAsync(test.Token);
        await BirdLookingGlassTests.AuthorizeAsync(collector, test.Token);
        await BirdLookingGlassTests.SupplySnapshotAsync(collector, "192.0.2.11", test.Token);
        await refresh;
        Assert.False(pending.IsCompleted);

        var status = Harness.CreateRequest("/v2/bird/status", new BirdStatusRequest());
        await harness.Router.HandleAsync(status);
        using var statusJson = ReadResponse(status);
        Assert.Equal("192.0.2.11", statusJson.RootElement.GetProperty("status").GetProperty("routerId").GetString());
        await live.SendAsync("0000 \n", test.Token);
        await pending.WaitAsync(test.Token);
        Assert.Equal(200, route.Response.StatusCode);
    }

    /// <summary>Checks whether the immediate startup collection has been published.</summary>
    /// <param name="lookingGlass">The fixture's background collector.</param>
    /// <returns>Whether a snapshot is available.</returns>
    private static bool SnapshotAvailable(BirdLookingGlass lookingGlass)
    {
        try
        {
            _ = lookingGlass.ReadStatus(includeDetails: true);
            return true;
        }
        catch (BirdCommandException)
        {
            return false;
        }
    }

    /// <summary>Reads a successful JSON response from an in-memory request exchange.</summary>
    /// <param name="request">The completed request and response.</param>
    /// <returns>The JSON response document.</returns>
    /// <exception cref="JsonException">The response body is not valid JSON.</exception>
    private static JsonDocument ReadResponse(DefaultHttpContext request)
    {
        Assert.Equal(200, request.Response.StatusCode);
        request.Response.Body.Position = 0;
        return JsonDocument.Parse(request.Response.Body);
    }

    /// <summary>Shows the effective query options to an administrator that accepts the extended format.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact]
    public async Task DaemonConfigReportsTheEffectiveBirdOptionsOnOptIn()
    {
        const string socketPath = "/run/custom-bird/lg.ctl";
        await using var harness = new Harness("Admin",
            birdOptions: new BirdOptions { Enabled = false, QuerySocketPath = socketPath, QueryRefreshSeconds = 30 });
        var request = Harness.CreateRequest("/v2/daemon/config");
        request.Request.Headers[SshApiProtocol.BirdDetailsHeader] = "1";
        await harness.Router.HandleAsync(request);
        using var config = ReadResponse(request);
        Assert.Equal(socketPath, config.RootElement.GetProperty("birdQuerySocketPath").GetString());
        Assert.Equal(30, config.RootElement.GetProperty("birdQueryRefreshSeconds").GetInt32());

        request = Harness.CreateRequest("/v2/daemon/config");
        await harness.Router.HandleAsync(request);
        using var legacy = ReadResponse(request);
        Assert.False(legacy.RootElement.TryGetProperty("birdQuerySocketPath", out _));
        Assert.False(legacy.RootElement.TryGetProperty("birdQueryRefreshSeconds", out _));
    }

    /// <summary>Checks the node metadata is built from the current role and trusted Unix peer.</summary>
    [Fact]
    public async Task NodeInfoReturnsTheVerifiedActorAndRequestId()
    {
        await using var harness = new Harness();
        var request = Harness.CreateRequest("/v2/info", method: HttpMethods.Get);
        var requestId = Guid.NewGuid().ToString("N");
        request.Request.Headers[SshApiProtocol.RequestIdHeader] = requestId;

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);
        Assert.Equal(requestId, request.Response.Headers[SshApiProtocol.RequestIdHeader].ToString());
        request.Response.Body.Position = 0;
        var info = await JsonSerializer.DeserializeAsync(request.Response.Body,
            Dn42JsonContext.Default.DaemonInfoResponse, TestContext.Current.CancellationToken);
        Assert.NotNull(info);
        Assert.Equal("ssh:testuser", info.Actor);
        Assert.Equal("cn1", info.NodeName);
        Assert.Equal(TrustRole.ReadOnly, info.Role);
        Assert.Equal(2, info.ProtocolVersion);
    }

    /// <summary>Checks that the older public and encrypted endpoints are unavailable.</summary>
    [Theory]
    [InlineData("/v1/health", "GET")]
    [InlineData("/v1/session", "POST")]
    [InlineData("/v1/trust/add", "POST")]
    public async Task LegacyEndpointsDoNotDispatch(string path, string method)
    {
        await using var harness = new Harness("Admin");
        var request = Harness.CreateRequest(path, method: method);

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status404NotFound, request.Response.StatusCode);
    }

    /// <summary>Checks that read-only operators cannot reach privileged routes, even with identity headers.</summary>
    [Theory]
    [InlineData("/v2/validate")]
    [InlineData("/v2/apply")]
    [InlineData("/v2/apply/confirm")]
    [InlineData("/v2/apply/rollback")]
    [InlineData("/v2/reconcile")]
    [InlineData("/v2/generations/rollback")]
    [InlineData("/v2/diagnostics")]
    [InlineData("/v2/daemon/config")]
    [InlineData("/v2/audit")]
    public async Task ReadOnlyAccountsCannotRunPrivilegedEndpoints(string path)
    {
        await using var harness = new Harness();
        var request = Harness.CreateRequest(path);
        request.Request.Headers["X-Dn42-Role"] = "Admin";

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status403Forbidden, request.Response.StatusCode);
    }

    /// <summary>Checks an already connected account loses access when the policy is replaced.</summary>
    [Fact]
    public async Task RemovingTheAccountRevokesSubsequentRequests()
    {
        await using var harness = new Harness("Admin");
        var first = Harness.CreateRequest("/v2/info", method: HttpMethods.Get);
        await harness.Router.HandleAsync(first);
        Assert.Equal(StatusCodes.Status200OK, first.Response.StatusCode);

        harness.Access.Replace(new SshAccessOptions());
        var revoked = Harness.CreateRequest("/v2/info", method: HttpMethods.Get);
        await harness.Router.HandleAsync(revoked);
        Assert.Equal(StatusCodes.Status403Forbidden, revoked.Response.StatusCode);
    }

    /// <summary>Checks that an orphaned blob is inaccessible even if its digest is known.</summary>
    [Fact]
    public async Task FilesOnlyReturnsReferencedContent()
    {
        await using var harness = new Harness();
        var referenced = harness.State.PutBlob([1, 2, 3]);
        var orphaned = harness.State.PutBlob([4, 5, 6]);
        harness.State.SaveState(new StateSnapshot
        {
            NodeName = "cn1",
            CurrentGeneration = 1,
            CurrentGenerationId = "generation",
            Assets = [new BirdAssetDescriptor { Id = "example", Path = "assets/example", Sha256 = referenced }]
        });
        var request = Harness.CreateRequest("/v2/files",
            new FilesRequest { Hashes = [referenced, orphaned, referenced] });

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);
        request.Response.Body.Position = 0;
        var files = await JsonSerializer.DeserializeAsync(request.Response.Body,
            Dn42JsonContext.Default.FilesResponse, TestContext.Current.CancellationToken);
        Assert.NotNull(files);
        Assert.Equal([1, 2, 3], files.Blobs[referenced]);
        Assert.DoesNotContain(orphaned, files.Blobs.Keys);
    }

    /// <summary>Checks that history pages read newest first and do not return the preceding page.</summary>
    [Fact]
    public async Task HistoryReturnsTheRequestedPageAndNextOffset()
    {
        await using var harness = new Harness();
        for (var index = 0; index < 4; index++)
        {
            harness.History.Append(new HistoryEntry
            {
                OperationId = $"operation-{index}",
                Actor = "ssh:testuser",
                Action = "apply",
                Result = "succeeded",
                Timestamp = DateTimeOffset.UnixEpoch.AddSeconds(index),
                Summary = "租户修改"
            });
        }

        var request = Harness.CreateRequest("/v2/history", new HistoryRequest { Limit = 1, Offset = 1 });
        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);
        request.Response.Body.Position = 0;
        var history = await JsonSerializer.DeserializeAsync(request.Response.Body,
            Dn42JsonContext.Default.HistoryResponse, TestContext.Current.CancellationToken);
        Assert.NotNull(history);
        var entry = Assert.Single(history.Entries);
        Assert.Equal("operation-2", entry.OperationId);
        Assert.Equal("租户修改", entry.Summary);
        Assert.Equal(2, history.NextOffset);
    }

    /// <summary>Checks that a preflight request which includes a secret value is rejected.</summary>
    [Theory]
    [InlineData("/v2/plan")]
    [InlineData("/v2/validate")]
    public async Task PreflightRejectsSecretValues(string path)
    {
        await using var harness = new Harness("Admin");
        var request = Harness.CreateRequest(path, new PlanRequest
        {
            Manifest = new ApplyManifest
            {
                NodeName = "cn1",
                RequestId = "preview",
                SecretValues = new Dictionary<string, string> { ["key"] = "value" }
            }
        });

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, request.Response.StatusCode);
    }

    /// <summary>Verifies that the normal apply endpoint accepts matching adoptions and reports drift as a conflict.</summary>
    /// <param name="matching">Whether the GRE key in the project matches the running link.</param>
    /// <returns>The asynchronous apply response assertions.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ApplyCanAdoptAnExistingTunnelThroughTheApi(bool matching)
    {
        await using var harness = new Harness("Admin", runner: new TunnelInventoryProcessRunner());
        var request = Harness.CreateRequest("/v2/apply", new ApplyRequest
        {
            OperationId = Guid.NewGuid().ToString("N"),
            Manifest = CreateChangedManifest("adopt-gre", new DesiredResources
            {
                Tunnels =
                [
                    new TunnelDesired
                    {
                        Id = "gre1", Name = "gre1", Kind = TunnelKind.Gre, DesiredState = DesiredPresence.Up,
                        AdoptExisting = true, Mtu = 1476, Addresses = ["2001:db8::1/64"], UnderlayInterface = "eth0",
                        Gre = new GreSettings { Local = "192.0.2.1", Remote = "192.0.2.2", Ttl = 64, Key = matching ? 42u : 43u }
                    }
                ]
            })
        });

        await harness.Router.HandleAsync(request);

        Assert.Equal(matching ? StatusCodes.Status200OK : StatusCodes.Status409Conflict, request.Response.StatusCode);
        if (matching)
        {
            Assert.Equal("gre1", Assert.Single(harness.State.LoadState()!.Resources.Tunnels).Name);
        }
        else
        {
            Assert.Null(harness.State.LoadState());
            request.Response.Body.Position = 0;
            var error = await JsonSerializer.DeserializeAsync(
                request.Response.Body, Dn42JsonContext.Default.ErrorResponse, TestContext.Current.CancellationToken);
            Assert.Equal("tunnel_adoption_mismatch", error?.Code);
        }
    }

    /// <summary>Checks that durable apply attempts survive restart and prevent replay with a different body.</summary>
    [Fact]
    public async Task ApplyIdempotencySurvivesCoordinatorRestart()
    {
        await using var harness = new Harness("Admin");
        var operationId = Guid.NewGuid().ToString("N");
        var payload = new ApplyRequest
        {
            OperationId = operationId,
            Manifest = CreateChangedManifest("apply")
        };
        var first = Harness.CreateRequest("/v2/apply", payload);
        await harness.Router.HandleAsync(first);
        Assert.Equal(StatusCodes.Status200OK, first.Response.StatusCode);
        var originalGeneration = harness.State.LoadState()!.CurrentGeneration;
        Assert.Null(harness.Coordinator.Operations.Get(operationId));

        await using var restarted = new Harness("Admin", harness.Root);
        var duplicate = Harness.CreateRequest("/v2/apply", payload);
        await restarted.Router.HandleAsync(duplicate);
        Assert.Equal(StatusCodes.Status200OK, duplicate.Response.StatusCode);
        Assert.Equal(originalGeneration, restarted.State.LoadState()!.CurrentGeneration);
        Assert.Equal(OperationState.Succeeded,
            restarted.Coordinator.GetOperation(operationId, "ssh:testuser", isAdmin: false)?.State);
        Assert.Null(restarted.Coordinator.GetOperation(operationId, "ssh:other", isAdmin: false));

        var conflicting = Harness.CreateRequest("/v2/apply", new ApplyRequest
        {
            OperationId = operationId,
            Manifest = CreateChangedManifest("different")
        });
        await restarted.Router.HandleAsync(conflicting);
        Assert.Equal(StatusCodes.Status409Conflict, conflicting.Response.StatusCode);
    }

    /// <summary>Verifies streamed hashing matches existing receipts for non-ASCII text and large blobs.</summary>
    /// <returns>The asynchronous endpoint test.</returns>
    [Fact]
    public async Task UnchangedApplyUsesTheExistingDigestAndRemainsQueryableAfterRestart()
    {
        await using var harness = new Harness("Admin");
        var operationId = Guid.NewGuid().ToString("N");
        var large = new byte[(1024 * 1024) + 1];
        large[^1] = 0xff;
        var small = "sample"u8.ToArray();
        var manifest = new ApplyManifest
        {
            NodeName = "cn1",
            RequestId = "无变更 😀",
            Blobs = new Dictionary<string, byte[]>
            {
                [ContentHash.Sha256Hex(large)] = large,
                [ContentHash.Sha256Hex(small)] = small
            }
        };
        var oldDigest = ContentHash.Sha256Hex(
            JsonSerializer.SerializeToUtf8Bytes(manifest, Dn42JsonContext.Default.ApplyManifest));
        var request = new ApplyRequest { OperationId = operationId, Manifest = manifest };
        var apply = Harness.CreateRequest("/v2/apply", request);

        await harness.Router.HandleAsync(apply);

        using (var body = ReadResponse(apply))
        {
            var operation = body.RootElement.GetProperty("operation");
            Assert.Equal(operationId, operation.GetProperty("id").GetString());
            Assert.False(operation.GetProperty("result").GetProperty("changed").GetBoolean());
            Assert.Equal(0, operation.GetProperty("result").GetProperty("state").GetProperty("currentGeneration").GetInt64());
        }

        var journal = new ApiApplyJournal(harness.Root);
        Assert.Equal(oldDigest, journal.Read(operationId)?.RequestDigest);
        Assert.Null(harness.Coordinator.Operations.Get(operationId));
        Assert.Single(Directory.EnumerateFiles(Path.Combine(harness.Root, "apply-operations")));

        await using var restarted = new Harness("Admin", harness.Root);
        var lookup = Harness.CreateRequest("/v2/operations/get", new OperationRequest { OperationId = operationId });
        await restarted.Router.HandleAsync(lookup);
        using (var body = ReadResponse(lookup))
        {
            Assert.False(body.RootElement.GetProperty("operation").GetProperty("result").GetProperty("changed").GetBoolean());
        }

        var replay = Harness.CreateRequest("/v2/apply", request);
        await restarted.Router.HandleAsync(replay);
        Assert.Equal(StatusCodes.Status200OK, replay.Response.StatusCode);

        var conflict = Harness.CreateRequest("/v2/apply", new ApplyRequest
        {
            OperationId = operationId,
            Manifest = new ApplyManifest { NodeName = "cn1", RequestId = "different" }
        });
        await restarted.Router.HandleAsync(conflict);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.Response.StatusCode);
        Assert.Single(Directory.EnumerateFiles(Path.Combine(harness.Root, "apply-operations")));
        Assert.Null(restarted.State.LoadState());
    }

    /// <summary>Verifies no-op success is returned only after the completed receipt is written.</summary>
    /// <returns>The asynchronous endpoint test.</returns>
    [Fact]
    public async Task UnchangedApplyCanBeRetriedWhenAdmissionCannotWriteTheReceipt()
    {
        await using var harness = new Harness("Admin");
        var receiptDirectory = Path.Combine(harness.Root, "apply-operations");
        await File.WriteAllTextAsync(receiptDirectory, "blocking file", TestContext.Current.CancellationToken);
        var id = Guid.NewGuid().ToString("N");
        var request = new ApplyRequest
        {
            OperationId = id,
            Manifest = new ApplyManifest { NodeName = "cn1", RequestId = "receipt-failure" }
        };
        var attempt = Harness.CreateRequest("/v2/apply", request);
        await harness.Router.HandleAsync(attempt);

        Assert.Equal(StatusCodes.Status500InternalServerError, attempt.Response.StatusCode);
        Assert.Null(harness.Coordinator.Operations.Get(id));
        Assert.Null(harness.State.LoadState());

        File.Delete(receiptDirectory);
        var retry = Harness.CreateRequest("/v2/apply", request);
        await harness.Router.HandleAsync(retry);
        Assert.Equal(StatusCodes.Status200OK, retry.Response.StatusCode);
        Assert.Equal(OperationState.Succeeded, new ApiApplyJournal(harness.Root).Read(id)?.Outcome?.State);
    }

    /// <summary>Tests the durable apply boundary independently of the HTTP response stream.</summary>
    [Fact]
    public async Task AcceptedApplyContinuesAfterDisconnect()
    {
        await using var harness = new Harness("Admin");
        using var disconnected = new CancellationTokenSource();
        var operationId = Guid.NewGuid().ToString("N");

        var outcome = await harness.Coordinator.ApplyFromApiAsync(
            CreateChangedManifest("apply-while-disconnected"),
            "ssh:testuser", operationId, () =>
            {
                disconnected.Cancel();
                return true;
            }, disconnected.Token);

        Assert.Equal(OperationState.Succeeded, outcome.State);
        Assert.Equal(operationId, harness.State.LoadState()?.LastApply?.OperationId);
    }

    /// <summary>Checks an obsolete rollback cannot clear or overwrite a different pending operation.</summary>
    [Fact]
    public async Task StaleRollbackLeavesTheCurrentPendingOperationIntact()
    {
        await using var harness = new Harness("Admin");
        _ = harness.Coordinator.Operations.Create("old", OperationState.Succeeded);
        harness.State.SaveState(new StateSnapshot
        {
            NodeName = "cn1",
            CurrentGenerationId = "generation",
            Pending = new PendingConfirmation
            {
                OperationId = "current",
                Deadline = DateTimeOffset.UtcNow.AddMinutes(1)
            }
        });

        await harness.Router.HandleAsync(Harness.CreateRequest(
            "/v2/apply/rollback", new RollbackRequest { OperationId = "old" }));

        Assert.Equal("current", harness.State.LoadState()?.Pending?.OperationId);
        Assert.Equal(OperationState.Succeeded, harness.Coordinator.Operations.Get("old")?.State);
    }

    /// <summary>Checks a valid descriptor can be previewed and that apply requires the corresponding value.</summary>
    [Fact]
    public async Task PreflightAcceptsAnUnuploadedWireGuardSecretDescriptor()
    {
        await using var harness = new Harness("Admin");
        var data = CreateChangedManifest("preview");
        var digest = ContentHash.Sha256Hex(Convert.ToBase64String(new byte[32]));
        var manifest = new ApplyManifest
        {
            NodeName = data.NodeName,
            RequestId = data.RequestId,
            Bird = data.Bird,
            Blobs = data.Blobs,
            Resources = new DesiredResources
            {
                Tunnels =
                [
                    new TunnelDesired
                    {
                        Id = "wg0",
                        Name = "wg0",
                        Kind = TunnelKind.WireGuard,
                        WireGuard = new WireGuardSettings { PrivateKeyRef = "wg0-key" }
                    }
                ],
                Secrets = [new SecretDescriptor { Id = "wg0-key", Label = "wg0-key", Sha256 = digest }]
            }
        };

        var preview = Harness.CreateRequest("/v2/validate", new ValidateRequest { Manifest = manifest });
        await harness.Router.HandleAsync(preview);
        Assert.Equal(StatusCodes.Status200OK, preview.Response.StatusCode);

        var apply = Harness.CreateRequest("/v2/apply",
            new ApplyRequest { OperationId = Guid.NewGuid().ToString("N"), Manifest = manifest });
        await harness.Router.HandleAsync(apply);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, apply.Response.StatusCode);
        Assert.False(harness.State.HasSecret("wg0-key"));
    }

    /// <summary>Checks that validation sends block-relative locations and preserves unmapped diagnostics.</summary>
    /// <returns>A task that verifies the serialized validation response.</returns>
    [Fact]
    public async Task ValidateReturnsBlockLocationForGeneratedConfigErrors()
    {
        var root = Path.Combine(Path.GetTempPath(), $"bird validation {Guid.NewGuid():N}");
        var configPath = Path.Combine(root, "candidate.conf");
        var located = $"bird: {configPath}:6:3 syntax error";
        var lineOnly = $"bird: {configPath}:6 syntax error";
        var shiftedColumn = $"bird: {configPath}:5:2 syntax error";
        var otherFile = $"bird: {configPath}.other:4:3 syntax error";
        var generatedHeader = $"bird: {configPath}:3:1 syntax error";
        const string sandboxError = "Validation worker exited with status 1.";
        var runner = new NoopProcessRunner(new ProcessResult
        {
            ExitCode = 1,
            StandardError = string.Join('\n', located, lineOnly, shiftedColumn, otherFile, generatedHeader, sandboxError)
        });
        await using var harness = new Harness("Admin",
            birdOptions: new BirdOptions { Root = root, ConfigFile = "candidate.conf" }, runner: runner);
        const string include = "include \"../../../assets/external.conf\";";
        var manifest = CreateChangedManifest("validate-location", blockContent: include + " @\ndefine EXAMPLE_VALUE = 42;\n");
        var asset = "# external"u8.ToArray();
        var hash = ContentHash.Sha256Hex(asset);
        manifest.Bird.Assets.Add(new BirdAssetDescriptor
        {
            Id = "external",
            Path = "assets/external.conf",
            Sha256 = hash,
            Size = asset.Length
        });
        manifest.Blobs.Add(hash, asset);
        var request = Harness.CreateRequest("/v2/validate", new ValidateRequest { Manifest = manifest });

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);
        request.Response.Body.Position = 0;
        var response = await JsonSerializer.DeserializeAsync(request.Response.Body,
            Dn42JsonContext.Default.ValidateResponse, TestContext.Current.CancellationToken);
        Assert.NotNull(response);
        Assert.False(response.Valid);
        Assert.Equal(new[] { located, lineOnly, shiftedColumn, otherFile, generatedHeader, sandboxError },
            response.Messages.Select(static message => message.Message));
        Assert.Equal("example:2", response.Messages[0].Target);
        Assert.Equal("example:2", response.Messages[1].Target);
        Assert.Equal(FormattableString.Invariant($"example:1:{include.Length + 2}"), response.Messages[2].Target);
        Assert.All(response.Messages.Skip(3), message => Assert.Equal(root, message.Target));
    }

    /// <summary>Checks that revocation before admission leaves no durable apply record.</summary>
    [Fact]
    public async Task RevokedQueuedApplyDoesNotBegin()
    {
        await using var harness = new Harness("Admin");
        var operationId = Guid.NewGuid().ToString("N");

        var error = await Assert.ThrowsAsync<ApplyException>(() => harness.Coordinator.ApplyFromApiAsync(
            CreateChangedManifest("revoked"), "ssh:testuser", operationId,
            static () => false, TestContext.Current.CancellationToken));

        Assert.Equal("forbidden", error.Code);
        Assert.Null(harness.Coordinator.GetOperation(operationId, "ssh:testuser", isAdmin: false));
        Assert.Null(harness.State.LoadState());
    }

    /// <summary>Checks that invalid confirmation deadlines fail before recording a generation or touching state.</summary>
    /// <param name="seconds">The invalid confirmation override.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(3601)]
    public async Task InvalidCommitDeadlineFailsBeforeMutation(int seconds)
    {
        await using var harness = new Harness("Admin");
        var desired = CreateChangedManifest("invalid-timeout");
        var id = Guid.NewGuid().ToString("N");
        var request = Harness.CreateRequest("/v2/apply", new ApplyRequest
        {
            OperationId = id,
            Manifest = new ApplyManifest
            {
                NodeName = desired.NodeName,
                RequestId = desired.RequestId,
                Bird = desired.Bird,
                Blobs = desired.Blobs,
                Options = new ManifestOptions { CommitConfirmSeconds = seconds }
            }
        });

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, request.Response.StatusCode);
        Assert.Null(harness.Coordinator.GetOperation(id, "ssh:testuser", isAdmin: true));
        Assert.Null(harness.State.LoadState());
        Assert.Empty(harness.State.ListGenerations());
    }

    /// <summary>Checks that a manual reconcile repeats its durable outcome after a daemon restart.</summary>
    [Fact]
    public async Task ReconcileIsIdempotentAcrossRestart()
    {
        await using var harness = new Harness("Admin");
        var id = Guid.NewGuid().ToString("N");
        var request = Harness.CreateRequest("/v2/reconcile", new ReconcileRequest { OperationId = id });
        await harness.Router.HandleAsync(request);
        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);

        await using var restart = new Harness("Admin", harness.Root);
        var again = Harness.CreateRequest("/v2/reconcile", new ReconcileRequest { OperationId = id });
        await restart.Router.HandleAsync(again);
        Assert.Equal(StatusCodes.Status200OK, again.Response.StatusCode);
        var outcome = restart.Coordinator.GetOperation(id, "ssh:testuser", isAdmin: false);
        Assert.Equal(OperationState.Succeeded, outcome?.State);
        Assert.False(outcome!.Result!.Changed);
    }

    /// <summary>Checks that a generation rollback uses the original operation ID and request digest.</summary>
    [Fact]
    public async Task GenerationRollbackUsesDurableOperationId()
    {
        await using var harness = new Harness("Admin");
        await harness.Coordinator.ApplyAsync(
            CreateChangedManifest("generation"), "ssh:testuser", TestContext.Current.CancellationToken);
        var id = Guid.NewGuid().ToString("N");
        var request = Harness.CreateRequest("/v2/generations/rollback",
            new RollbackRequest { OperationId = id, Generation = 1 });
        await harness.Router.HandleAsync(request);
        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);

        await using var restart = new Harness("Admin", harness.Root);
        var replay = Harness.CreateRequest("/v2/generations/rollback",
            new RollbackRequest { OperationId = id, Generation = 1 });
        await restart.Router.HandleAsync(replay);
        Assert.Equal(StatusCodes.Status200OK, replay.Response.StatusCode);
        Assert.Equal(OperationState.Succeeded, restart.Coordinator.GetOperation(id, "ssh:testuser", isAdmin: false)?.State);

        var conflict = Harness.CreateRequest("/v2/generations/rollback",
            new RollbackRequest { OperationId = id, Generation = 2 });
        await restart.Router.HandleAsync(conflict);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.Response.StatusCode);
    }

    /// <summary>Builds a small apply that creates a generation.</summary>
    /// <param name="requestId">Identifier of the test request.</param>
    /// <param name="resources">An optional set of desired network resources.</param>
    /// <param name="blockContent">The source text of the BIRD block.</param>
    /// <returns>A manifest containing an enabled BIRD block.</returns>
    private static ApplyManifest CreateChangedManifest(
        string requestId, DesiredResources? resources = null, string blockContent = "define EXAMPLE_VALUE = 42;\n")
    {
        var data = Encoding.UTF8.GetBytes(blockContent);
        var hash = ContentHash.Sha256Hex(data);
        return new ApplyManifest
        {
            NodeName = "cn1",
            RequestId = requestId,
            Resources = resources ?? new DesiredResources(),
            Bird = new BirdDesiredState
            {
                Blocks =
                [
                    new BirdBlockDescriptor
                    {
                        Id = "example",
                        Scope = BirdBlockScope.Node,
                        Kind = BirdBlockKind.Defines,
                        Sha256 = hash,
                        Size = data.Length
                    }
                ]
            },
            Blobs = new Dictionary<string, byte[]> { [hash] = data }
        };
    }

    /// <summary>Owns a router, policy and scratch state directory for endpoint tests.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        /// <summary>Indicates whether this harness owns its storage directory.</summary>
        private readonly bool _ownsRoot;

        /// <summary>Creates a router with one trusted Unix peer.</summary>
        /// <param name="role">Role granted to the test account.</param>
        /// <param name="root">Optional existing state directory for restart tests.</param>
        /// <param name="birdOptions">Optional BIRD configuration supplied by a socket fixture.</param>
        /// <param name="runner">Optional process runner supplying command output.</param>
        /// <param name="tools">Optional executable paths for daemon commands.</param>
        public Harness(
            string role = "ReadOnly",
            string? root = null,
            BirdOptions? birdOptions = null,
            IProcessRunner? runner = null,
            ToolOptions? tools = null)
        {
            _ownsRoot = root is null;
            Root = root ?? Path.Combine(Path.GetTempPath(), $"dn42-api-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
            var configuration = new DaemonConfiguration
            {
                NodeName = "cn1",
                Storage = new StorageOptions { Root = Root, RuntimeDirectory = Path.Combine(Root, "run") },
                Bird = birdOptions ?? new BirdOptions { Enabled = false, Root = Path.Combine(Root, "bird") },
                Tools = tools ?? new ToolOptions(),
                Network = new NetworkOptions { Backend = "runtime-only" }
            };
            Access = new SshAccessPolicy(new SshAccessOptions
            {
                Principals = [new SshAccessPrincipal { Uid = 1001, Account = "testuser", Role = role }]
            });
            State = new StateStore(Root);
            History = new HistoryStore(Root);
            Coordinator = new ApplyCoordinator(
                configuration, State, runner ?? new NoopProcessRunner(), new OperationManager(),
                NullLogger<ApplyCoordinator>.Instance);
            LookingGlass = new BirdLookingGlass(configuration.Bird, NullLogger<BirdLookingGlass>.Instance);
            Router = new ApiRouter(
                configuration, new DaemonIdentity { NodeName = "cn1", DaemonVersion = "test" }, State,
                Coordinator, LookingGlass,
                History, new AuditLog(Root), NullLogger<ApiRouter>.Instance, Access);
        }

        /// <summary>Gets the isolated storage directory.</summary>
        public string Root { get; }

        /// <summary>Gets the router under test.</summary>
        public ApiRouter Router { get; }

        /// <summary>Gets the BIRD service used by the fixture.</summary>
        public BirdLookingGlass LookingGlass { get; }

        /// <summary>Gets the current peer authorization policy.</summary>
        public SshAccessPolicy Access { get; }

        /// <summary>Gets the state store used by the router.</summary>
        public StateStore State { get; }

        /// <summary>Gets the history store used by the router.</summary>
        public HistoryStore History { get; }

        /// <summary>Gets the apply coordinator used by the router.</summary>
        public ApplyCoordinator Coordinator { get; }

        /// <summary>Creates a request with source-generated JSON and an optional Unix peer feature.</summary>
        /// <param name="path">Path of the endpoint.</param>
        /// <param name="payload">Optional request body.</param>
        /// <param name="uid">Unix UID or null to omit peer credentials.</param>
        /// <param name="method">HTTP request method.</param>
        /// <returns>A request with memory-backed streams.</returns>
        public static DefaultHttpContext CreateRequest(
            string path, object? payload = null, int? uid = 1001, string method = "POST")
        {
            var context = new DefaultHttpContext();
            if (uid is { } userId)
            {
                context.Features.Set(new SshPeerUidFeature((uint)userId));
            }

            context.Request.Path = path;
            context.Request.Method = method;
            var value = payload ?? new EmptyRequest();
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Dn42JsonContext.Default.GetTypeInfo(value.GetType())!);
            context.Request.Body = new MemoryStream(bytes);
            context.Request.ContentLength = bytes.Length;
            context.Response.Body = new MemoryStream();
            return context;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            Router.Dispose();
            await LookingGlass.DisposeAsync();
            await Coordinator.DisposeAsync();
            if (_ownsRoot)
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }

    /// <summary>Emulates the configured ip executable for an interface inventory query.</summary>
    private sealed class InterfaceInventoryProcessRunner : IProcessRunner
    {
        /// <summary>Gets the executable name configured in the daemon options.</summary>
        public const string Executable = "/test/sbin/ip";

        /// <summary>Gets the number of inventory queries issued by the endpoint.</summary>
        public int Calls { get; private set; }

        /// <inheritdoc />
        public Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal(Executable, fileName);
            Assert.Equal(["-j", "-d", "addr", "show"], arguments);

            return Task.FromResult(new ProcessResult
            {
                StandardOutput = """
                    [
                      {
                        "ifindex": 2, "ifname": "eth0", "mtu": 1500,
                        "flags": ["BROADCAST", "UP"], "operstate": "DOWN",
                        "addr_info": [
                          { "family": "inet", "local": "192.0.2.10", "prefixlen": 24 },
                          { "family": "inet6", "local": "2001:db8::10", "prefixlen": 64 },
                          { "family": "inet6", "local": "fe80::10", "prefixlen": 64 }
                        ]
                      },
                      {
                        "ifindex": 3, "ifname": "anycast0", "mtu": 1420,
                        "flags": ["BROADCAST", "NOARP"],
                        "linkinfo": { "info_kind": "dummy" },
                        "addr_info": [{ "family": "inet", "local": "192.0.2.11", "prefixlen": 32 }]
                      },
                      {
                        "ifindex": 4, "ifname": "dummy0", "mtu": 1500,
                        "flags": ["BROADCAST", "NOARP", "UP"],
                        "linkinfo": { "info_kind": "dummy" },
                        "addr_info": [{ "family": "inet", "local": "192.0.2.12", "prefixlen": 32 }]
                      }
                    ]
                    """
            });
        }
    }

    /// <summary>Emulates iproute2 and wg inventory without invoking host networking commands.</summary>
    private sealed class TunnelInventoryProcessRunner : IProcessRunner
    {
        /// <inheritdoc />
        public Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (arguments)
            {
                case ["-j", "-d", "addr", "show"]:
                    return Task.FromResult(new ProcessResult
                    {
                        StandardOutput = """
                            [
                              {"ifname":"wg0","mtu":1420,"flags":["UP"],"operstate":"UP","linkinfo":{"info_kind":"wireguard"}},
                              {"ifname":"gre1","mtu":1476,"flags":["UP"],"linkinfo":{"info_kind":"gre"}},
                              {"ifname":"tunl1","mtu":1480,"flags":[],"linkinfo":{"info_kind":"ipip"}},
                              {"ifname":"missing0","mtu":1500,"flags":[],"linkinfo":{"info_kind":"dummy"}}
                            ]
                            """
                    });
                case ["-j", "-d", "link", "show", "dev", "missing0"]:
                    return Task.FromResult(new ProcessResult { ExitCode = 1 });
                case ["-j", "-d", "link", "show", "dev", "wg0"]:
                    return Task.FromResult(new ProcessResult
                    {
                        StandardOutput = """
                            [{"ifname":"wg0","mtu":1420,"flags":["UP"],"linkinfo":{"info_kind":"wireguard"}}]
                            """
                    });
                case ["-j", "-d", "link", "show", "dev", "gre1"]:
                    return Task.FromResult(new ProcessResult
                    {
                        StandardOutput = """
                            [{"ifname":"gre1","mtu":1476,"flags":["UP"],"linkinfo":{"info_kind":"gre","info_data":{
                              "local":"192.0.2.1","remote":"192.0.2.2","link":"eth0","ttl":64,
                              "ikey":"0.0.0.42","okey":"0.0.0.42","pmtudisc":true
                            }}}]
                            """
                    });
                case ["-j", "-d", "link", "show", "dev", "tunl1"]:
                    return Task.FromResult(new ProcessResult
                    {
                        StandardOutput = """
                            [{"ifname":"tunl1","mtu":1480,"flags":[],"linkinfo":{"info_kind":"ipip","info_data":{
                              "local":"198.51.100.1","remote":"198.51.100.2","ttl":0,"proto":"mplsip"
                            }}}]
                            """
                    });
                case ["-j", "addr", "show", "dev", _]:
                    return Task.FromResult(new ProcessResult
                    {
                        StandardOutput = """
                            [{"addr_info":[{"family":"inet6","local":"2001:db8::1","prefixlen":64}]}]
                            """
                    });
                case ["show", "wg0", "dump"]:
                    return Task.FromResult(new ProcessResult
                    {
                        StandardOutput = "test-private-key\ttest-public-key\t51820\t0xca6c\n" +
                                         "test-peer-public\ttest-peer-psk\t192.0.2.2:51820\tfd00::/8\t0\t12\t34\t25\n"
                    });
                default:
                    throw new InvalidOperationException($"Unexpected test command {fileName} {string.Join(' ', arguments)}");
            }
        }
    }

    /// <summary>
    /// Emulates successful commands and optionally supplies a BIRD validation result.
    /// </summary>
    /// <param name="validation">The result to return when the runner invokes BIRD with <c>-p</c>.</param>
    private sealed class NoopProcessRunner(ProcessResult? validation = null) : IProcessRunner
    {
        /// <summary>
        /// Performs run async.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="timeout">The timeout.</param>
        /// <param name="workingDirectory">The working directory.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(arguments.Contains("-p", StringComparer.Ordinal) && validation is not null
                ? validation
                : new ProcessResult { ExitCode = 0 });
        }
    }
}
