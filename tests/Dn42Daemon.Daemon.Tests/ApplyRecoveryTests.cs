using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Apply;
using Microsoft.Extensions.Logging.Abstractions;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>Exercises the actual durable apply state machine across process lifetimes.</summary>
public sealed class ApplyRecoveryTests
{
    /// <summary>The authenticated operator used for persisted API lookups.</summary>
    private const string Actor = "ssh:fixture";

    /// <summary>The first locally generated secret before-image.</summary>
    private const string PreviousSecret = "fixture-old-secret";

    /// <summary>The replacement value submitted with provisional interface changes.</summary>
    private const string CandidateSecret = "fixture-new-secret";

    /// <summary>A synthetic key that represents the live private key in the fixture.</summary>
    private static readonly string s_privateKey = Convert.ToBase64String(Enumerable.Repeat((byte)17, 32).ToArray());

    /// <summary>A synthetic key that represents the live peer PSK in the fixture.</summary>
    private static readonly string s_peerPsk = Convert.ToBase64String(Enumerable.Repeat((byte)34, 32).ToArray());

    /// <summary>The fixture peer's public key.</summary>
    private static readonly string s_peerPublicKey = Convert.ToBase64String(Enumerable.Repeat((byte)51, 32).ToArray());

    /// <summary>
    /// A provisional change retains the old generation even with retention set to one. A restarted
    /// coordinator restores expired changes or finalizes an unexpired change after confirmation.
    /// </summary>
    /// <param name="expired">Whether the clock advances past the persisted confirmation deadline.</param>
    /// <returns>A task verifying restart recovery and the final state.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RestartWithProvisionalGenerationRestoresOrFinalizesItsCheckpoint(bool expired)
    {
        using var fixture = new RecoveryFixture();
        var token = TestContext.Current.CancellationToken;
        var operationId = Guid.NewGuid().ToString("N");

        await using (var first = fixture.StartCoordinator())
        {
            var baseline = await first.ApplyAsync(Manifest(0, PreviousSecret), Actor, token);
            Assert.Equal(OperationState.Succeeded, baseline.State);
            var provisional = await first.ApplyFromApiAsync(
                Manifest(1, CandidateSecret, Physical("eth0", 1400)), Actor, operationId, static () => true, token);
            Assert.Equal(OperationState.AwaitingConfirmation, provisional.State);
            Assert.Equal(operationId, fixture.Store.LoadState()?.Pending?.OperationId);
            Assert.NotNull(fixture.Store.LoadGeneration(1));
            Assert.NotNull(fixture.Store.LoadGeneration(2));
            Assert.Equal(1400, fixture.Runner.GetMtu("eth0"));
            Assert.Equal(CandidateSecret, fixture.ReadSecret());
            Assert.True(File.Exists(fixture.JournalPath));

            using var journal = JsonDocument.Parse(File.ReadAllBytes(fixture.JournalPath));
            Assert.Equal(PreviousSecret, journal.RootElement.GetProperty("previousSecrets").GetProperty("fixture").GetString());
            Assert.Equal(1500, journal.RootElement.GetProperty("previousInterfaces").GetProperty("eth0").GetProperty("mtu").GetInt32());
        }

        if (expired)
        {
            fixture.Clock.Now = fixture.Clock.Now.AddMinutes(2);
        }

        await using var restarted = fixture.StartCoordinator();
        await restarted.InitializeAsync(token);
        var outcome = restarted.GetOperation(operationId, Actor, isAdmin: false);
        Assert.NotNull(outcome);
        if (expired)
        {
            Assert.Equal(OperationState.RolledBack, outcome.State);
            Assert.Equal(1, fixture.Store.LoadState()?.CurrentGeneration);
            Assert.Equal(1500, fixture.Runner.GetMtu("eth0"));
            Assert.Equal(PreviousSecret, fixture.ReadSecret());
            Assert.NotNull(fixture.Store.LoadGeneration(1));
            Assert.Null(fixture.Store.LoadGeneration(2));
        }
        else
        {
            Assert.Equal(OperationState.AwaitingConfirmation, outcome.State);
            Assert.Equal(operationId, outcome.Result?.Pending?.OperationId);
            Assert.Equal(2, fixture.Store.LoadState()?.CurrentGeneration);
            Assert.NotNull(fixture.Store.LoadGeneration(1));
            Assert.True(File.Exists(fixture.JournalPath));

            var confirmed = await restarted.ConfirmAsync(operationId, token);
            Assert.Equal(OperationState.Succeeded, confirmed.State);
            Assert.Equal(OperationState.Succeeded, restarted.GetOperation(operationId, Actor, isAdmin: false)?.State);
            Assert.Equal(2, fixture.Store.LoadState()?.CurrentGeneration);
            Assert.Equal(1400, fixture.Runner.GetMtu("eth0"));
            Assert.Equal(CandidateSecret, fixture.ReadSecret());
            Assert.Null(fixture.Store.LoadGeneration(1));
            Assert.NotNull(fixture.Store.LoadGeneration(2));
        }

        Assert.Null(fixture.Store.LoadState()?.Pending);
        Assert.False(File.Exists(fixture.JournalPath));
    }

    /// <summary>Finishes a durable confirmation even if the daemon stopped before clearing the pending marker.</summary>
    [Fact]
    public async Task RestartAfterCommitDecisionDoesNotUndoLiveState()
    {
        using var fixture = new RecoveryFixture();
        var token = TestContext.Current.CancellationToken;
        var id = Guid.NewGuid().ToString("N");

        await using (var first = fixture.StartCoordinator())
        {
            await first.ApplyAsync(Manifest(0, PreviousSecret), Actor, token);
            var pending = await first.ApplyFromApiAsync(
                Manifest(1, CandidateSecret, Physical("eth0", 1400)), Actor, id, static () => true, token);
            Assert.Equal(OperationState.AwaitingConfirmation, pending.State);
        }

        var journal = JsonNode.Parse(File.ReadAllText(fixture.JournalPath))!.AsObject();
        journal["phase"] = "Committed";
        File.WriteAllText(fixture.JournalPath, journal.ToJsonString());
        fixture.Clock.Now = fixture.Clock.Now.AddMinutes(2);

        await using var restarted = fixture.StartCoordinator();
        await restarted.InitializeAsync(token);

        Assert.Equal(OperationState.Succeeded, restarted.GetOperation(id, Actor, isAdmin: false)?.State);
        Assert.Equal(2, fixture.Store.LoadState()?.CurrentGeneration);
        Assert.Null(fixture.Store.LoadState()?.Pending);
        Assert.Equal(1400, fixture.Runner.GetMtu("eth0"));
        Assert.Equal(CandidateSecret, fixture.ReadSecret());
        Assert.False(File.Exists(fixture.JournalPath));
    }

    /// <summary>Restores both interfaces and the secret when a later command fails after a side effect.</summary>
    /// <returns>A task verifying the observed undo order and durable result.</returns>
    [Fact]
    public async Task FailureAfterSecondInterfaceMutationCompensatesBothBeforeImages()
    {
        using var fixture = new RecoveryFixture();
        var token = TestContext.Current.CancellationToken;
        var operationId = Guid.NewGuid().ToString("N");
        fixture.Runner.FailAfterChanging = ("eth1", 1390);

        await using (var coordinator = fixture.StartCoordinator())
        {
            await coordinator.ApplyAsync(Manifest(0, PreviousSecret), Actor, token);
            var failed = await coordinator.ApplyFromApiAsync(
                Manifest(1, CandidateSecret, Physical("eth0", 1400), Physical("eth1", 1390)),
                Actor, operationId, static () => true, token);
            Assert.Equal(OperationState.RolledBack, failed.State);
            Assert.Equal([("eth0", 1400), ("eth1", 1390), ("eth1", 1500), ("eth0", 1500)], fixture.Runner.Changes);
            Assert.Equal(1500, fixture.Runner.GetMtu("eth0"));
            Assert.Equal(1500, fixture.Runner.GetMtu("eth1"));
            Assert.Equal(PreviousSecret, fixture.ReadSecret());
            Assert.Equal(1, fixture.Store.LoadState()?.CurrentGeneration);
            Assert.False(File.Exists(fixture.JournalPath));
        }

        await using var restarted = fixture.StartCoordinator();
        await restarted.InitializeAsync(token);
        Assert.Equal(OperationState.RolledBack, restarted.GetOperation(operationId, Actor, isAdmin: false)?.State);
        Assert.Equal(1500, fixture.Runner.GetMtu("eth0"));
        Assert.Equal(1500, fixture.Runner.GetMtu("eth1"));
    }

    /// <summary>Retains an unverifiable rollback on disk and prevents new writes until compensation succeeds.</summary>
    /// <returns>A task verifying preservation during restart and explicit recovery.</returns>
    [Fact]
    public async Task RecoveryRequiredBlocksNewMutationsAfterRestart()
    {
        using var fixture = new RecoveryFixture();
        var token = TestContext.Current.CancellationToken;
        var operationId = Guid.NewGuid().ToString("N");
        fixture.Runner.FailAfterChanging = ("eth0", 1400);
        fixture.Runner.RefuseChange = ("eth0", 1500);

        await using (var coordinator = fixture.StartCoordinator())
        {
            await coordinator.ApplyAsync(Manifest(0, PreviousSecret), Actor, token);
            var failed = await coordinator.ApplyFromApiAsync(
                Manifest(1, CandidateSecret, Physical("eth0", 1400)), Actor, operationId, static () => true, token);
            Assert.Equal(OperationState.RecoveryRequired, failed.State);
            Assert.True(File.Exists(fixture.JournalPath));
            Assert.Equal(1400, fixture.Runner.GetMtu("eth0"));
        }

        await using var restarted = fixture.StartCoordinator();
        var changesBeforeRestart = fixture.Runner.Changes.Count;
        await restarted.InitializeAsync(token);
        var rejected = await Assert.ThrowsAsync<ApplyException>(() =>
            restarted.ApplyAsync(Manifest(1, CandidateSecret), Actor, token));
        Assert.Equal("recovery_required", rejected.Code);
        Assert.Equal(changesBeforeRestart, fixture.Runner.Changes.Count);
        Assert.Equal(OperationState.RecoveryRequired, restarted.GetOperation(operationId, Actor, isAdmin: false)?.State);

        fixture.Runner.RefuseChange = null;
        var rolledBack = await restarted.RollbackAsync(operationId, token, static () => true);
        Assert.Equal(OperationState.RolledBack, rolledBack.State);
        Assert.Equal(1500, fixture.Runner.GetMtu("eth0"));
        Assert.Equal(PreviousSecret, fixture.ReadSecret());
        Assert.False(File.Exists(fixture.JournalPath));
    }

    /// <summary>Rejects an invalid confirmation timeout before changing the secret store or a physical link.</summary>
    /// <param name="timeout">The out-of-range timeout supplied in the incoming manifest.</param>
    /// <returns>A task verifying the node did not enter a mutation.</returns>
    [Theory]
    [InlineData(0)]
    [InlineData(3601)]
    public async Task OutOfRangeConfirmationWindowHasNoSideEffects(int timeout)
    {
        using var fixture = new RecoveryFixture();
        var token = TestContext.Current.CancellationToken;
        await using var coordinator = fixture.StartCoordinator();
        await coordinator.ApplyAsync(Manifest(0, PreviousSecret), Actor, token);
        var candidate = BuildManifest(1, CandidateSecret, new ManifestOptions { CommitConfirmSeconds = timeout },
            [Physical("eth0", 1400)]);

        var rejected = await Assert.ThrowsAsync<ApplyException>(() =>
            coordinator.ApplyAsync(candidate, Actor, token));

        Assert.Equal("invalid_manifest", rejected.Code);
        Assert.Empty(fixture.Runner.Changes);
        Assert.Equal(PreviousSecret, fixture.ReadSecret());
        Assert.Equal(1, fixture.Store.LoadState()?.CurrentGeneration);
        Assert.False(File.Exists(fixture.JournalPath));
    }

    /// <summary>Checks that first push registers each supported tunnel without touching the existing device.</summary>
    /// <param name="kind">The existing tunnel protocol.</param>
    /// <returns>The asynchronous apply and persistence assertions.</returns>
    [Theory]
    [InlineData(TunnelKind.Gre)]
    [InlineData(TunnelKind.IpIp)]
    [InlineData(TunnelKind.WireGuard)]
    public async Task AdoptionRegistersMatchingLiveTunnelWithoutRecreatingIt(TunnelKind kind)
    {
        using var fixture = new RecoveryFixture();
        await using var coordinator = fixture.StartCoordinator();
        var token = TestContext.Current.CancellationToken;
        var manifest = AdoptionManifest(kind);

        var result = await coordinator.ApplyAsync(manifest, Actor, token);

        Assert.Equal(OperationState.Succeeded, result.State);
        var applied = Assert.Single(fixture.Store.LoadState()!.Resources.Tunnels);
        Assert.Equal(kind, applied.Kind);
        Assert.Equal(applied.Name, Assert.Single(fixture.Store.LoadGeneration(1)!.Resources.Tunnels).Name);
        Assert.Equal(0, fixture.Runner.TunnelWrites);
        Assert.False(File.Exists(fixture.JournalPath));
        if (kind == TunnelKind.WireGuard)
        {
            Assert.Equal(0xca6cu, applied.WireGuard!.FwMark);
            Assert.True(fixture.Store.TryGetSecret("adopt-private", out var privateKey));
            Assert.Equal(s_privateKey, privateKey);
        }
    }

    /// <summary>Checks that a declared endpoint may differ from the address the kernel reports.</summary>
    /// <returns>The asynchronous apply and adoption assertions.</returns>
    [Fact]
    public async Task AdoptionAcceptsEndpointThatDiffersFromTheLiveAddress()
    {
        using var fixture = new RecoveryFixture();
        await using var coordinator = fixture.StartCoordinator();
        var token = TestContext.Current.CancellationToken;
        var manifest = AdoptionManifest(TunnelKind.WireGuard, "endpoint");

        var result = await coordinator.ApplyAsync(manifest, Actor, token);

        Assert.Equal(OperationState.Succeeded, result.State);
        var applied = Assert.Single(fixture.Store.LoadState()!.Resources.Tunnels);
        Assert.Equal("192.0.2.5:51820", Assert.Single(applied.WireGuard!.Peers).Endpoint);
        Assert.Equal(0, fixture.Runner.TunnelWrites);
        Assert.False(File.Exists(fixture.JournalPath));
    }

    /// <summary>Checks that adoption rejects unverified settings and secrets before any mutation.</summary>
    /// <param name="kind">The current protocol being adopted.</param>
    /// <param name="difference">The configuration input that disagrees with the observation.</param>
    /// <returns>The asynchronous rejection assertions.</returns>
    [Theory]
    [InlineData(TunnelKind.Gre, "key")]
    [InlineData(TunnelKind.IpIp, "underlay")]
    [InlineData(TunnelKind.Gre, "address")]
    [InlineData(TunnelKind.WireGuard, "private")]
    [InlineData(TunnelKind.WireGuard, "psk")]
    [InlineData(TunnelKind.WireGuard, "fwmark")]
    [InlineData(TunnelKind.Gre, "read-failed")]
    [InlineData(TunnelKind.Gre, "no-opt-in")]
    public async Task AdoptionRejectsDifferencesBeforeWriting(TunnelKind kind, string difference)
    {
        using var fixture = new RecoveryFixture();
        await using var coordinator = fixture.StartCoordinator();
        var token = TestContext.Current.CancellationToken;
        var manifest = AdoptionManifest(kind, difference);
        if (difference == "read-failed")
        {
            fixture.Runner.UnreadableTunnel = "gre42";
        }

        var error = await Assert.ThrowsAsync<ApplyException>(() => coordinator.ApplyAsync(manifest, Actor, token));

        Assert.Equal(difference == "no-opt-in" ? "tunnel_state_unverifiable" : "tunnel_adoption_mismatch", error.Code);
        Assert.Null(fixture.Store.LoadState());
        Assert.Null(fixture.ReadSecret());
        Assert.False(fixture.Store.TryGetSecret("adopt-private", out _));
        Assert.Empty(fixture.Runner.Changes);
        Assert.Equal(0, fixture.Runner.TunnelWrites);
        Assert.False(File.Exists(fixture.JournalPath));
    }

    /// <summary>Checks automatic and restarted compensation for an apply that attempted adoption.</summary>
    /// <param name="abortBeforeConfirmation">Whether a later interface command should fail immediately.</param>
    /// <returns>The asynchronous apply and recovery assertions.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnsuccessfulAdoptionLeavesTheOriginalTunnelAndRestoresNodeState(bool abortBeforeConfirmation)
    {
        using var fixture = new RecoveryFixture();
        var token = TestContext.Current.CancellationToken;
        var operationId = Guid.NewGuid().ToString("N");
        await using (var coordinator = fixture.StartCoordinator())
        {
            await coordinator.ApplyAsync(Manifest(0, PreviousSecret), Actor, token);
            if (abortBeforeConfirmation)
            {
                fixture.Runner.FailAfterChanging = ("eth0", 1400);
            }

            var result = await coordinator.ApplyFromApiAsync(
                AdoptionManifest(TunnelKind.WireGuard, generation: 1, changeInterface: true),
                Actor, operationId, static () => true, token);
            Assert.Equal(abortBeforeConfirmation ? OperationState.RolledBack : OperationState.AwaitingConfirmation, result.State);
            if (!abortBeforeConfirmation)
            {
                Assert.Single(fixture.Store.LoadState()!.Resources.Tunnels);
                using var journal = JsonDocument.Parse(File.ReadAllBytes(fixture.JournalPath));
                Assert.Equal(0, journal.RootElement.GetProperty("tunnels").GetArrayLength());
            }
        }

        if (!abortBeforeConfirmation)
        {
            await using var restarted = fixture.StartCoordinator();
            await restarted.InitializeAsync(token);
            var result = await restarted.RollbackAsync(operationId, token, static () => true);
            Assert.Equal(OperationState.RolledBack, result.State);
        }

        var state = fixture.Store.LoadState();
        Assert.NotNull(state);
        Assert.Equal(1, state.CurrentGeneration);
        Assert.Empty(state.Resources.Tunnels);
        Assert.Null(fixture.Store.LoadGeneration(2));
        Assert.False(fixture.Store.TryGetSecret("adopt-private", out _));
        Assert.False(fixture.Store.TryGetSecret("adopt-psk", out _));
        Assert.Equal(PreviousSecret, fixture.ReadSecret());
        Assert.Equal(1500, fixture.Runner.GetMtu("eth0"));
        Assert.Equal(0, fixture.Runner.TunnelWrites);
        Assert.False(File.Exists(fixture.JournalPath));
    }

    /// <summary>Builds the declaration that would be produced by importing a fixture tunnel.</summary>
    /// <param name="kind">The tunnel protocol.</param>
    /// <param name="difference">An optional modification used to test rejection.</param>
    /// <param name="generation">The current node generation.</param>
    /// <param name="changeInterface">Whether to include a live physical link update.</param>
    /// <returns>The desired manifest with the matching proposed keys.</returns>
    private static ApplyManifest AdoptionManifest(TunnelKind kind, string? difference = null,
        long generation = 0, bool changeInterface = false)
    {
        var name = kind switch
        {
            TunnelKind.Gre => "gre42",
            TunnelKind.IpIp => "ipip42",
            _ => "wg0"
        };
        var tunnel = new TunnelDesired
        {
            Id = name,
            Name = name,
            Kind = kind,
            DesiredState = DesiredPresence.Up,
            AdoptExisting = difference != "no-opt-in",
            Mtu = 1420,
            Addresses = difference == "address" ? [] : ["2001:db8::1/64"],
            UnderlayInterface = kind == TunnelKind.WireGuard ? null : difference == "underlay" ? "eth1" : "eth0",
            Gre = kind == TunnelKind.Gre ? new GreSettings
            {
                Local = "192.0.2.1",
                Remote = "198.51.100.1",
                Ttl = 64,
                Key = difference == "key" ? 99u : 42u
            } : null,
            IpIp = kind == TunnelKind.IpIp ? new IpIpSettings
            {
                Local = "192.0.2.1",
                Remote = "198.51.100.1"
            } : null,
            WireGuard = kind == TunnelKind.WireGuard ? new WireGuardSettings
            {
                ListenPort = 51820,
                FwMark = difference == "fwmark" ? null : 0xca6cu,
                PrivateKeyRef = "adopt-private",
                Peers =
                [
                    new WireGuardPeer
                    {
                        PublicKey = s_peerPublicKey,
                        PresharedKeyRef = "adopt-psk",
                        Endpoint = difference == "endpoint" ? "192.0.2.5:51820" : "192.0.2.2:51820",
                        AllowedIps = ["fd00::/8"],
                        PersistentKeepalive = 25
                    }
                ]
            } : null
        };
        var keys = new Dictionary<string, string>();
        if (kind == TunnelKind.WireGuard)
        {
            keys.Add("adopt-private", difference == "private" ? s_peerPsk : s_privateKey);
            keys.Add("adopt-psk", difference == "psk" ? s_privateKey : s_peerPsk);
        }

        return BuildManifest(generation, CandidateSecret, new ManifestOptions(),
            changeInterface ? [Physical("eth0", 1400)] : [], [tunnel], keys);
    }

    /// <summary>Creates an enabled physical interface with an observable MTU.</summary>
    /// <param name="name">The fixture's interface name.</param>
    /// <param name="mtu">The desired MTU.</param>
    /// <returns>A configuration that triggers commit confirmation when it changes the interface.</returns>
    private static InterfaceDesired Physical(string name, int mtu)
    {
        return new InterfaceDesired
        {
            Id = name,
            Name = name,
            Kind = InterfaceKind.Physical,
            DesiredState = DesiredPresence.Up,
            AdoptExisting = true,
            Mtu = mtu
        };
    }

    /// <summary>Builds a desired generation with the default confirmation window.</summary>
    /// <param name="generation">The currently active generation.</param>
    /// <param name="secret">The new secret value.</param>
    /// <param name="interfaces">The intended physical interfaces.</param>
    /// <returns>A valid manifest for the fixture node.</returns>
    private static ApplyManifest Manifest(long generation, string secret, params InterfaceDesired[] interfaces)
    {
        return BuildManifest(generation, secret, new ManifestOptions(), interfaces);
    }

    /// <summary>Builds a nonempty BIRD configuration and matching secret descriptor for an apply.</summary>
    /// <param name="generation">The currently active generation.</param>
    /// <param name="secret">The fixture's secret value.</param>
    /// <param name="options">The optional confirmation override.</param>
    /// <param name="interfaces">The intended physical interfaces.</param>
    /// <param name="tunnels">The optional desired tunnels.</param>
    /// <param name="keys">The optional WireGuard key values submitted with the manifest.</param>
    /// <returns>The manifest used to exercise durable mutations.</returns>
    private static ApplyManifest BuildManifest(long generation, string secret, ManifestOptions options,
        IReadOnlyList<InterfaceDesired> interfaces, IReadOnlyList<TunnelDesired>? tunnels = null,
        IReadOnlyDictionary<string, string>? keys = null)
    {
        var block = "define RECOVERY_SITE = 1;"u8.ToArray();
        var hash = ContentHash.Sha256Hex(block);
        var values = keys is null ? new Dictionary<string, string>() : new Dictionary<string, string>(keys);
        values.Add("fixture", secret);
        return new ApplyManifest
        {
            NodeName = "recovery-test",
            BaseGeneration = generation,
            RequestId = Guid.NewGuid().ToString("N"),
            Bird = new BirdDesiredState
            {
                Blocks = [new BirdBlockDescriptor
                {
                    Id = "node.site",
                    Scope = BirdBlockScope.Node,
                    Kind = BirdBlockKind.Defines,
                    Sha256 = hash,
                    Size = block.Length
                }]
            },
            Blobs = new Dictionary<string, byte[]> { [hash] = block },
            Resources = new DesiredResources
            {
                Interfaces = [.. interfaces],
                Tunnels = tunnels is null ? [] : [.. tunnels],
                Secrets = [.. values.Select(static pair =>
                    new SecretDescriptor { Id = pair.Key, Label = pair.Key, Sha256 = ContentHash.Sha256Hex(pair.Value) })]
            },
            SecretValues = values,
            Options = options
        };
    }

    /// <summary>Owns a temporary state root and a simulated kernel shared by multiple coordinators.</summary>
    private sealed class RecoveryFixture : IDisposable
    {
        /// <summary>The temporary state root for this node.</summary>
        private readonly string _root = Directory.CreateTempSubdirectory("dn42-recovery-").FullName;

        /// <summary>Initializes the state store beneath the temporary node root.</summary>
        public RecoveryFixture()
        {
            Store = new StateStore(_root);
        }

        /// <summary>Gets the storage shared by restarted coordinators.</summary>
        internal StateStore Store { get; }

        /// <summary>Gets the simulated Linux links.</summary>
        internal FakeIpRunner Runner { get; } = new();

        /// <summary>Gets the adjustable startup and deadline clock.</summary>
        internal RecoveryClock Clock { get; } = new();

        /// <summary>Gets the private write-ahead journal path.</summary>
        internal string JournalPath => Path.Combine(_root, "apply-recovery.json");

        /// <summary>Creates an independent coordinator from the same durable state.</summary>
        /// <returns>A fresh coordinator without the original operation's in-memory context.</returns>
        internal ApplyCoordinator StartCoordinator()
        {
            var configuration = new DaemonConfiguration
            {
                NodeName = "recovery-test",
                Storage = new StorageOptions
                {
                    Root = _root,
                    RuntimeDirectory = Path.Combine(_root, "run"),
                    KeepGenerations = 1
                },
                Bird = new BirdOptions { Enabled = false, Root = Path.Combine(_root, "bird") },
                Network = new NetworkOptions { Backend = "runtime-only", CommitConfirmSeconds = 90 }
            };
            return new ApplyCoordinator(configuration, new StateStore(_root), Runner, new OperationManager(),
                NullLogger<ApplyCoordinator>.Instance, Clock);
        }

        /// <summary>Reads the currently active fixture secret from durable node state.</summary>
        /// <returns>The stored secret value.</returns>
        internal string? ReadSecret()
        {
            return Store.TryGetSecret("fixture", out var value) ? value : null;
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    /// <summary>Allows the test to advance the startup clock without waiting for a real timer.</summary>
    private sealed class RecoveryClock : TimeProvider
    {
        /// <summary>Gets or sets the current simulated time.</summary>
        internal DateTimeOffset Now { get; set; } = new(2026, 11, 27, 0, 0, 0, TimeSpan.Zero);

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow()
        {
            return Now;
        }
    }

    /// <summary>Simulates MTU mutation and snapshots without reading or modifying host network links.</summary>
    private sealed class FakeIpRunner : IProcessRunner
    {
        /// <summary>Stores the MTU of each pre-existing physical interface.</summary>
        private readonly Dictionary<string, int> _mtus = new(StringComparer.Ordinal)
        {
            ["eth0"] = 1500,
            ["eth1"] = 1500
        };

        /// <summary>Gets or sets a command that will fail after changing the link.</summary>
        internal (string Name, int Mtu)? FailAfterChanging { get; set; }

        /// <summary>Gets or sets a command that will fail without changing the link.</summary>
        internal (string Name, int Mtu)? RefuseChange { get; set; }

        /// <summary>Gets the ordered successful and partial MTU mutations.</summary>
        internal List<(string Name, int Mtu)> Changes { get; } = [];

        /// <summary>Gets the number of attempted live tunnel mutations.</summary>
        internal int TunnelWrites { get; private set; }

        /// <summary>Gets or sets a tunnel whose per-device link query fails.</summary>
        internal string? UnreadableTunnel { get; set; }

        /// <summary>Reads the active MTU of the fixture link.</summary>
        /// <param name="name">The interface name.</param>
        /// <returns>The current simulated MTU.</returns>
        internal int GetMtu(string name)
        {
            return _mtus[name];
        }

        /// <inheritdoc />
        public Task<ProcessResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout,
            string? workingDirectory, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (arguments)
            {
                case ["-j", "-d", "addr", "show"]:
                    return Task.FromResult(new ProcessResult
                    {
                        StandardOutput = """[{"ifname":"gre42","linkinfo":{"info_kind":"gre"}}]"""
                    });
                case ["-j", "-d", "link", "show", "dev", ("gre42" or "ipip42" or "wg0") and var name]:
                    return Task.FromResult(name == UnreadableTunnel
                        ? new ProcessResult { ExitCode = 1 }
                        : new ProcessResult { StandardOutput = TunnelLink(name) });
                case ["-j", "addr", "show", "dev", "gre42" or "ipip42" or "wg0"]:
                    return Task.FromResult(new ProcessResult
                    {
                        StandardOutput = """
                            [{"addr_info":[
                              {"family":"inet6","local":"2001:db8::1","prefixlen":64,"scope":"global"},
                              {"family":"inet6","local":"fe80::1","prefixlen":64,"scope":"link"}
                            ]}]
                            """
                    });
                case ["show", "wg0", "dump"]:
                    return Task.FromResult(new ProcessResult
                    {
                        StandardOutput = $"{s_privateKey}\tfixture-public\t51820\t0xca6c\n" +
                                         $"{s_peerPublicKey}\t{s_peerPsk}\t192.0.2.2:51820\tfd00::/8\t0\t0\t0\t25\n"
                    });
                case ["link", "del" or "set" or "add", "dev", "gre42" or "ipip42" or "wg0", ..]:
                case ["tunnel", _, "gre42" or "ipip42", ..]:
                case ["setconf" or "syncconf", "wg0", ..]:
                    TunnelWrites++;
                    throw new InvalidOperationException("Adoption attempted to write an existing tunnel.");
                case ["-j", "-d", "link", "show", "dev", var name]:
                    return Task.FromResult(new ProcessResult
                    {
                        ExitCode = 0,
                        StandardOutput = JsonSerializer.Serialize(new[]
                        {
                            new { ifname = name, flags = new[] { "UP" }, mtu = _mtus[name] }
                        })
                    });
                case ["-j", "addr", "show", "dev", _]:
                    return Task.FromResult(new ProcessResult { ExitCode = 0, StandardOutput = "[]" });
                case ["link", "set", "dev", var name, "mtu", var text]:
                    var mtu = int.Parse(text, CultureInfo.InvariantCulture);
                    if (RefuseChange == (name, mtu))
                    {
                        return Task.FromResult(new ProcessResult { ExitCode = 1, StandardError = "fixture refused MTU" });
                    }

                    _mtus[name] = mtu;
                    Changes.Add((name, mtu));
                    return Task.FromResult(FailAfterChanging == (name, mtu)
                        ? new ProcessResult { ExitCode = 1, StandardError = "fixture failed after setting MTU" }
                        : new ProcessResult { ExitCode = 0 });
                default:
                    throw new InvalidOperationException($"Unexpected fixture command: {fileName} {string.Join(' ', arguments)}");
            }
        }

        /// <summary>Provides the detailed iproute2 output for the requested fixture tunnel.</summary>
        /// <param name="name">The live link name.</param>
        /// <returns>The kernel link attributes.</returns>
        private static string TunnelLink(string name)
        {
            return name switch
            {
                "gre42" => """
                    [{"ifname":"gre42","flags":["UP"],"mtu":1420,"linkinfo":{"info_kind":"gre","info_data":{
                      "local":"192.0.2.1","remote":"198.51.100.1","ttl":64,"link":"eth0","ikey":"0.0.0.42","okey":"0.0.0.42"
                    }}}]
                    """,
                "ipip42" => """
                    [{"ifname":"ipip42","flags":["UP"],"mtu":1420,"linkinfo":{"info_kind":"ipip","info_data":{
                      "local":"192.0.2.1","remote":"198.51.100.1","ttl":0,"link":"eth0","proto":"ipip"
                    }}}]
                    """,
                _ => """[{"ifname":"wg0","flags":["UP"],"mtu":1420,"linkinfo":{"info_kind":"wireguard"}}]"""
            };
        }
    }
}
