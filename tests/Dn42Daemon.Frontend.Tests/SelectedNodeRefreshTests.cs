using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Text;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Tests periodic refresh and configuration synchronization at the workspace entry point.</summary>
public sealed class SelectedNodeRefreshTests
{
    /// <summary>One round refreshes all four pages using one applied-state request.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task RefreshSharesStateAndPreservesTheOpenGeneration()
    {
        using var session = new FrontendTestSession();
        using var model = session.CreateMainViewModel();
        var fake = session.Connection;
        fake.State = FakeDaemonConnection.CreateState("cn1", 0);
        fake.Generations.Add(Summary(3));
        fake.Audit = new AuditResponse { ChainValid = true };

        await model.RefreshSelectedNodeAsync(static () => true);
        Assert.Equal(1, fake.PullCount);
        Assert.Equal(1, fake.AuditCount);
        Assert.True(model.Network.IsLiveLoaded);
        Assert.True(model.Push.IsRemoteLoaded);
        Assert.True(model.Status.HasBirdStatus);
        Assert.True(model.Status.HasState);
        Assert.True(model.Audit.ChainValid);
        var selected = Assert.Single(model.Audit.Generations);

        fake.Generations.Insert(0, Summary(4));
        await model.RefreshSelectedNodeAsync(static () => true);
        Assert.Same(selected, model.Audit.SelectedGeneration);
        Assert.Equal(4, model.Audit.Generations[0].Generation);
        Assert.Equal(2, fake.PullCount);
    }

    /// <summary>The fleet selection controls refresh, including for read-only connections.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task RefreshTracksFleetSelectionAndReadOnlyPermissions()
    {
        using var session = new FrontendTestSession();
        using var model = session.CreateMainViewModel();
        var fake = session.Connection;
        var other = model.Fleet.Nodes.First(node => node.Name != "cn1");
        model.Fleet.SelectedNode = other;
        Assert.Equal(other.Name, model.Network.SelectedNodeName);

        await model.RefreshSelectedNodeAsync(static () => true);
        Assert.Equal(0, fake.PullCount);

        fake.Role = TrustRole.ReadOnly;
        fake.SimulateConnected(other.Name);
        fake.State = FakeDaemonConnection.CreateState(other.Name, 0);
        fake.Generations.Add(Summary(1));
        await model.RefreshSelectedNodeAsync(static () => true);

        Assert.Equal(1, fake.PullCount);
        Assert.Equal(0, fake.AuditCount);
        Assert.Single(model.Audit.Generations);
        Assert.True(model.Network.IsLiveLoaded);
    }

    /// <summary>An in-flight refresh is exclusive and results from a deselected node are discarded.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task ChangingSelectionDiscardsLateResults()
    {
        using var session = new FrontendTestSession();
        using var model = session.CreateMainViewModel();
        var fake = session.Connection;
        var result = new TaskCompletionSource<StateSnapshot>();
        fake.StateReader = _ => result.Task;

        var first = model.RefreshSelectedNodeAsync(static () => true);
        await model.RefreshSelectedNodeAsync(static () => true);
        Assert.Equal(1, fake.PullCount);
        model.Fleet.SelectedNode = model.Fleet.Nodes.First(node => node.Name != "cn1");
        result.SetResult(FakeDaemonConnection.CreateState("cn1", 0));
        await first;

        Assert.False(model.Push.IsRemoteLoaded);
        Assert.False(model.Status.HasState);
        Assert.False(model.Network.IsLiveLoaded);
        Assert.Equal(0, fake.AuditCount);
    }

    /// <summary>A newer generation updates the selected node and preserves project-wide data.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task NewerConfirmedDeploymentSynchronizesResourcesAndBirdBlocks()
    {
        using var session = new FrontendTestSession();
        using var model = session.CreateMainViewModel();
        var snapshot = session.Service.Snapshot!;
        var node = snapshot.Nodes["cn1"];
        var other = snapshot.Nodes.First(pair => pair.Key != "cn1");
        var oldGlobal = snapshot.GlobalBlocks;
        var block = SetupDeployment(session, DateTimeOffset.UtcNow.AddMinutes(2));

        await model.RefreshSelectedNodeAsync(static () => true);

        Assert.Same(oldGlobal, snapshot.GlobalBlocks);
        Assert.Same(other.Value, snapshot.Nodes[other.Key]);
        Assert.Same(node.Identity, snapshot.Nodes["cn1"].Identity);
        Assert.Equal("deployed0", Assert.Single(snapshot.Nodes["cn1"].Interfaces).Name);
        Assert.Contains(snapshot.NodeBlocks["cn1"].Blocks, item => item.Id == block.Id &&
            item.Content == "# deployed change\n");
        Assert.True(session.Service.IsDirty);
        Assert.True(model.Network.IsLiveLoaded);
        Assert.Equal("6", model.Push.GenerationText);
        Assert.Equal("6", model.Status.GenerationText);
        Assert.Empty(ProjectStore.Load(session.Service.ProjectRoot!).Nodes["cn1"].Interfaces);

        await model.SaveProjectCommand.ExecuteAsync(null);
        await model.RefreshSelectedNodeAsync(static () => true);
        Assert.False(session.Service.IsDirty);
        Assert.Equal("deployed0", Assert.Single(ProjectStore.Load(session.Service.ProjectRoot!).Nodes["cn1"].Interfaces).Name);
        Assert.Equal(3, session.Connection.PullCount);
    }

    /// <summary>Pending remote deployments, older generations and local drafts do not replace the project.</summary>
    /// <param name="condition">The reason the deployment must not be imported.</param>
    /// <returns>A task representing the test.</returns>
    [Theory]
    [InlineData("pending")]
    [InlineData("older")]
    [InlineData("dirty")]
    [InlineData("editor")]
    [InlineData("corrupt")]
    public async Task UnsafeOrUnreadyDeploymentsKeepLocalConfiguration(string condition)
    {
        using var session = new FrontendTestSession();
        using var model = session.CreateMainViewModel();
        var node = session.Service.Snapshot!.Nodes["cn1"];
        var createdAt = DateTimeOffset.UtcNow.AddMinutes(condition == "older" ? -2 : 2);
        var pending = condition == "pending"
            ? new PendingConfirmation { OperationId = "pending", Deadline = createdAt, Summary = "Pending" }
            : null;
        var block = SetupDeployment(session, createdAt, pending);
        if (condition == "dirty")
        {
            session.Service.MarkDirty();
        }

        if (condition == "corrupt")
        {
            session.Connection.Files[block.Sha256] = [1, 2, 3];
        }

        await model.RefreshSelectedNodeAsync(() => condition != "editor");

        Assert.Same(node, session.Service.Snapshot.Nodes["cn1"]);
        Assert.True(model.Network.IsLiveLoaded);
        Assert.Equal("6", model.Push.GenerationText);
        Assert.Equal(condition == "pending", model.Push.HasPendingConfirmation);
        Assert.Equal(condition == "dirty", session.Service.IsDirty);
    }

    /// <summary>Generation changes during content download defer the local import.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task SupersededGenerationIsNotImported()
    {
        using var session = new FrontendTestSession();
        using var model = session.CreateMainViewModel();
        SetupDeployment(session, DateTimeOffset.UtcNow.AddMinutes(2));
        var initial = session.Connection.State!;
        session.Connection.StateReader = _ => Task.FromResult(session.Connection.PullCount == 1
            ? initial
            : FakeDaemonConnection.CreateState("cn1", 7));

        await model.RefreshSelectedNodeAsync(static () => true);

        Assert.Equal(2, session.Connection.PullCount);
        Assert.False(session.Service.IsDirty);
        Assert.Empty(session.Service.Snapshot!.Nodes["cn1"].Interfaces);
    }

    /// <summary>Automatic resource refresh uses the project assignment and displays other remote-only references.</summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task RefreshShowsProjectAndRemoteOnlySecretReferences()
    {
        using var session = new FrontendTestSession();
        using var model = session.CreateMainViewModel();
        session.Service.UpdateNodeResources("cn1", [],
        [
            new TunnelDesired
            {
                Id = "wg0",
                Name = "wg0",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Up,
                WireGuard = new WireGuardSettings { PrivateKeyRef = "wg0-key" }
            },
            new TunnelDesired
            {
                Id = "wg1",
                Name = "wg1",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Up,
                WireGuard = new WireGuardSettings { PrivateKeyRef = "wg1-key" }
            }
        ]);
        var key = WireGuardKeyGenerator.Generate();
        var store = new ProjectWireGuardKeys(session.Service.ProjectRoot!);
        store.Add("primary", key.PrivateKey, privateNodeName: "cn1", new WireGuardKeyTarget("cn1", "wg0-key"));
        session.Connection.State = new StateSnapshot
        {
            NodeName = "cn1",
            CurrentGenerationId = "gen",
            Resources = new DesiredResources
            {
                Secrets = [new SecretDescriptor { Id = "wg1-key", Label = "wg1-key", Sha256 = new string('a', 64) }]
            }
        };

        await model.RefreshSelectedNodeAsync(static () => true);

        Assert.Equal(SecretVault.ComputeFingerprint(key.PrivateKey),
            model.Network.Secrets.Single(row => row.SecretId == "wg0-key").LocalFingerprint);
        Assert.Contains("仅节点", model.Network.Secrets.Single(row => row.SecretId == "wg1-key").SourceLabel,
            StringComparison.Ordinal);

        model.Network.SelectedNodeName = model.Fleet.Nodes.First(node => node.Name != "cn1").Name;
        Assert.Empty(model.Network.Secrets);
    }

    /// <summary>Creates a fake generation with one additional resource and one downloadable block.</summary>
    /// <param name="session">The project and connection under test.</param>
    /// <param name="createdAt">The deployment time.</param>
    /// <param name="pending">A confirmation that has not yet been committed, if any.</param>
    /// <returns>The new remote block descriptor.</returns>
    private static BirdBlockDescriptor SetupDeployment(
        FrontendTestSession session, DateTimeOffset createdAt, PendingConfirmation? pending = null)
    {
        var manifest = ApplyManifestBuilder.Build(session.Service.Snapshot!, "cn1", null).Manifest;
        var content = Encoding.UTF8.GetBytes("# deployed change\n");
        var block = new BirdBlockDescriptor
        {
            Id = "node.remote",
            Sha256 = ContentHash.Sha256Hex(content),
            Size = content.Length,
            Kind = BirdBlockKind.Raw,
            Scope = BirdBlockScope.Node
        };
        var resources = new DesiredResources
        {
            Interfaces =
            [
                new InterfaceDesired
                {
                    Id = "deployed0",
                    Name = "deployed0",
                    Kind = InterfaceKind.Dummy,
                    DesiredState = DesiredPresence.Up
                }
            ]
        };
        var generation = new GenerationRecord
        {
            Generation = 6,
            GenerationId = "gen-6",
            CreatedAt = createdAt,
            Actor = "admin",
            BirdConfHash = new string('a', 64),
            Blocks = [.. manifest.Bird.Blocks, block],
            Assets = manifest.Bird.Assets,
            DisabledGlobalBlockIds = manifest.Bird.DisabledGlobalBlockIds,
            Resources = resources
        };
        session.Connection.Files.Add(block.Sha256, content);
        session.Connection.GenerationRecords.Add(generation.Generation, generation);
        session.Connection.Generations.Add(Summary(generation.Generation));
        session.Connection.State = new StateSnapshot
        {
            NodeName = "cn1",
            CurrentGeneration = generation.Generation,
            CurrentGenerationId = generation.GenerationId,
            Blocks = generation.Blocks,
            Assets = generation.Assets,
            Resources = resources,
            Pending = pending,
            LastApply = new LastApplySummary
            {
                AppliedAt = createdAt,
                Actor = generation.Actor,
                OperationId = "operation",
                Result = "succeeded"
            }
        };
        return block;
    }

    /// <summary>Creates one row for the fake daemon's generation list.</summary>
    /// <param name="generation">The generation number.</param>
    /// <returns>The generation summary supplied to the audit page.</returns>
    private static GenerationSummary Summary(long generation)
    {
        return new GenerationSummary
        {
            Generation = generation,
            GenerationId = $"gen-{generation}",
            Actor = "admin",
            BirdConfHash = new string('a', 64)
        };
    }
}
