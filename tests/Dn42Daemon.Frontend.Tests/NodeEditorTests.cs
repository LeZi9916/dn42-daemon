using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Contains unit tests for node editor.
/// </summary>
public sealed class NodeEditorTests
{
    /// <summary>
    /// The node editor does not embed local connection settings.
    /// </summary>
    [Fact]
    public void CreateModeBuildsConfigurationWithoutEmbeddingConnection()
    {
        using var project = new TemporaryProject();
        var viewModel = new NodeEditorViewModel();
        viewModel.Load(existing: null, identity: null);
        viewModel.NodeName = "zz9";

        var built = viewModel.TryBuild(out var result, out var errors);

        Assert.True(built, string.Join(Environment.NewLine, errors));
        Assert.NotNull(result);
        Assert.Equal(NodeEditorMode.Create, result!.Mode);
        Assert.Equal(string.Empty, result.OriginalName);
        Assert.Equal("zz9", result.Configuration.Name);
        Assert.Equal(IdentitySource.Form, result.Configuration.Identity.Source);
        Assert.Null(result.Configuration.Connection);
        Assert.NotNull(result.IdentityBlockContent);
        Assert.False(string.IsNullOrWhiteSpace(result.IdentityBlockContent));
        Assert.False(viewModel.HasErrors);
    }

    /// <summary>
    /// Validation rejects invalid name and duplicate name.
    /// </summary>
    [Fact]
    public void ValidationRejectsInvalidNameAndDuplicateName()
    {
        using var project = new TemporaryProject();
        var viewModel = new NodeEditorViewModel();
        viewModel.Load(existing: null, identity: null);
        viewModel.NodeName = "CN1";

        Assert.False(viewModel.TryBuild(out _, out var nameErrors));
        Assert.Contains(nameErrors, error => error.Contains("节点名称", StringComparison.Ordinal));
        Assert.True(viewModel.HasErrors);

        viewModel.NodeName = "cn1";
        viewModel.IsNodeNameTaken = name => string.Equals(name, "cn1", StringComparison.Ordinal);

        Assert.False(viewModel.TryBuild(out _, out var duplicateErrors));
        Assert.Contains(duplicateErrors, error => error.Contains("已存在", StringComparison.Ordinal));
    }

    /// <summary>
    /// Editor keeps custom variables and validates them.
    /// </summary>
    [Fact]
    public void EditorKeepsCustomVariablesAndValidatesThem()
    {
        using var project = new TemporaryProject();
        var existing = new NodeConfiguration
        {
            Name = "zz9",
            Variables = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["CUSTOM_FLAG"] = "true"
            }
        };
        var viewModel = new NodeEditorViewModel();
        viewModel.Load(existing, existing.Identity);

        Assert.Contains(
            viewModel.Variables,
            row => row.IsCustom && string.Equals(row.Name, "CUSTOM_FLAG", StringComparison.Ordinal));

        viewModel.AddVariableCommand.Execute(null);
        var duplicate = viewModel.Variables.Last();
        duplicate.Name = "CUSTOM_FLAG";
        duplicate.Value = "false";

        Assert.False(viewModel.TryBuild(out _, out var duplicateErrors));
        Assert.Contains(duplicateErrors, error => error.Contains("重复", StringComparison.Ordinal));

        viewModel.Variables.Remove(duplicate);
        viewModel.AddVariableCommand.Execute(null);
        var builtInShadow = viewModel.Variables.Last();
        builtInShadow.Name = "OWNIP";
        builtInShadow.Value = "172.22.137.211";

        Assert.False(viewModel.TryBuild(out _, out var shadowErrors));
        Assert.Contains(shadowErrors, error => error.Contains("内置变量", StringComparison.Ordinal));
    }

    /// <summary>
    /// Saving node preserves the loaded identity.
    /// </summary>
    [Fact]
    public void SavingNodePreservesTheLoadedIdentity()
    {
        using var project = new TemporaryProject();
        var service = CreateLoadedService(project);
        var existing = service.Snapshot!.Nodes["de1"];
        var identityBlock = service.Snapshot.NodeBlocks["de1"].Blocks.Single(block =>
            string.Equals(block.Id, "node.id", StringComparison.Ordinal));
        var originalContent = identityBlock.Content;

        var viewModel = new NodeEditorViewModel();
        viewModel.Load(existing, existing.Identity, service.Snapshot);

        Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
        Assert.Equal(existing.Identity.OwnIpv4, result!.Configuration.Identity.OwnIpv4);
        Assert.Equal(existing.Identity.InternalAsn, result.Configuration.Identity.InternalAsn);
        Assert.Equal(existing.Identity.OwnIpv4, existing.Identity.OwnIpv4);
        Assert.Equal(originalContent, result.IdentityBlockContent);
        Assert.Null(result.Configuration.Connection);
    }

    /// <summary>
    /// Add node creates identity block and raises nodes changed.
    /// </summary>
    [Fact]
    public void AddNodeCreatesIdentityBlockAndRaisesNodesChanged()
    {
        using var project = new TemporaryProject();
        var service = CreateLoadedService(project);
        var raised = 0;
        service.NodesChanged += (_, _) => raised++;

        var configuration = new NodeConfiguration
        {
            Name = "zz1",
            Identity = new NodeIdentity
            {
                Source = IdentitySource.File,
                OwnIpv4 = "172.22.137.241",
                OwnIpv6 = "fdb6:fc6a:e66c:7200::f1",
                InternalAsn = 4233770123,
                NodeId = 11,
                Region = 42,
                Country = 1124,
                MinBandwidth = 25
            }
        };

        var added = service.AddNode(configuration);

        Assert.Equal(IdentitySource.Form, added.Identity.Source);
        Assert.Same(added, service.Snapshot!.Nodes["zz1"]);
        Assert.Contains("zz1", service.Snapshot.Project.Nodes);
        Assert.True(service.Snapshot.NodeBlocks.TryGetValue("zz1", out var blocks));
        Assert.NotNull(blocks);
        var identityBlock = Assert.Single(blocks!.Blocks);
        Assert.Equal("node.id", identityBlock.Id);
        Assert.Equal(BirdBlockKind.Defines, identityBlock.Kind);
        Assert.Equal(0, identityBlock.Order);
        Assert.False(string.IsNullOrWhiteSpace(identityBlock.Content));
        Assert.True(service.IsDirty);
        Assert.Equal(1, raised);
    }

    /// <summary>
    /// Add node rejects invalid or duplicate names.
    /// </summary>
    [Fact]
    public void AddNodeRejectsInvalidOrDuplicateNames()
    {
        using var project = new TemporaryProject();
        var service = CreateLoadedService(project);

        Assert.Throws<ArgumentException>(() => service.AddNode(new NodeConfiguration { Name = "INVALID" }));
        Assert.Throws<InvalidOperationException>(() => service.AddNode(new NodeConfiguration { Name = "cn1" }));
    }

    /// <summary>
    /// Update node preserves interfaces tunnels and other blocks.
    /// </summary>
    [Fact]
    public void UpdateNodePreservesInterfacesTunnelsAndOtherBlocks()
    {
        using var project = new TemporaryProject();
        var service = CreateLoadedService(project);
        var snapshot = service.Snapshot!;
        var existing = snapshot.Nodes["ca1"];
        existing.Interfaces.Add(new InterfaceDesired { Id = "if-ca1", Name = "dn42_ca1" });
        existing.Tunnels.Add(new TunnelDesired
        {
            Id = "tun-ca1",
            Name = "wg_ca1",
            Kind = TunnelKind.WireGuard
        });

        var blockSet = snapshot.NodeBlocks["ca1"];
        var identityBlock = blockSet.Blocks.Single(block =>
            string.Equals(block.Id, "node.id", StringComparison.Ordinal));
        var originalIdentityContent = identityBlock.Content;
        var otherBlocks = blockSet.Blocks
            .Where(block => !string.Equals(block.Id, "node.id", StringComparison.Ordinal))
            .ToDictionary(block => block.Id, block => block.Content, StringComparer.Ordinal);
        var blockCount = blockSet.Blocks.Count;

        var raised = 0;
        service.NodesChanged += (_, _) => raised++;

        var updatedIdentity = new NodeIdentity
        {
            Source = IdentitySource.File,
            OwnIpv4 = "172.22.137.240",
            OwnIpv6 = existing.Identity.OwnIpv6,
            InternalAsn = existing.Identity.InternalAsn,
            Inet = existing.Identity.Inet,
            NodeId = existing.Identity.NodeId,
            Region = existing.Identity.Region,
            Country = existing.Identity.Country,
            MinBandwidth = existing.Identity.MinBandwidth,
            RouteOriginLargeCommunity = existing.Identity.RouteOriginLargeCommunity,
            RouteRegionLargeCommunity = existing.Identity.RouteRegionLargeCommunity,
            NodeOwnIpLargeCommunity = existing.Identity.NodeOwnIpLargeCommunity,
            RouterId = existing.Identity.RouterId
        };

        service.UpdateNode(new NodeConfiguration
        {
            Name = "ca1",
            Identity = updatedIdentity,
            Variables = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["CUSTOM_FLAG"] = "true"
            }
        });

        var updated = service.Snapshot!.Nodes["ca1"];
        Assert.Equal(IdentitySource.Form, updated.Identity.Source);
        Assert.Equal("172.22.137.240", updated.Identity.OwnIpv4);
        Assert.Equal("true", updated.Variables["CUSTOM_FLAG"]);
        Assert.Single(updated.Interfaces);
        Assert.Equal("dn42_ca1", updated.Interfaces[0].Name);
        Assert.Single(updated.Tunnels);
        Assert.Equal("wg_ca1", updated.Tunnels[0].Name);
        Assert.Equal(blockCount, service.Snapshot.NodeBlocks["ca1"].Blocks.Count);

        var updatedBlocks = service.Snapshot.NodeBlocks["ca1"].Blocks;
        var updatedIdentityBlock = updatedBlocks.Single(block =>
            string.Equals(block.Id, "node.id", StringComparison.Ordinal));
        Assert.NotEqual(originalIdentityContent, updatedIdentityBlock.Content);
        Assert.Contains("172.22.137.240", updatedIdentityBlock.Content, StringComparison.Ordinal);
        foreach (var pair in otherBlocks)
        {
            var block = updatedBlocks.Single(candidate => string.Equals(candidate.Id, pair.Key, StringComparison.Ordinal));
            Assert.Equal(pair.Value, block.Content);
        }

        Assert.True(service.IsDirty);
        Assert.Equal(1, raised);
    }

    /// <summary>
    /// Update node without identity change leaves identity block content.
    /// </summary>
    [Fact]
    public void UpdateNodeWithoutIdentityChangeLeavesIdentityBlockContent()
    {
        using var project = new TemporaryProject();
        var service = CreateLoadedService(project);
        var snapshot = service.Snapshot!;
        var existing = snapshot.Nodes["cn1"];
        var identityBlock = snapshot.NodeBlocks["cn1"].Blocks.Single(block =>
            string.Equals(block.Id, "node.id", StringComparison.Ordinal));
        var originalContent = identityBlock.Content;

        service.UpdateNode(new NodeConfiguration
        {
            Name = "cn1",
            Identity = existing.Identity,
            Connection = new NodeConnectionSettings
            {
                BaseUrl = "http://127.0.0.1:8787/"
            }
        });

        var updatedBlock = service.Snapshot!.NodeBlocks["cn1"].Blocks.Single(block =>
            string.Equals(block.Id, "node.id", StringComparison.Ordinal));
        Assert.Equal(originalContent, updatedBlock.Content);
        Assert.NotNull(service.Snapshot.Nodes["cn1"].Connection);
    }

    /// <summary>The built-in preview includes the node's generated Bird configuration.</summary>
    [Fact]
    public void PreviewBuildsBirdConfFromDraftNode()
    {
        using var project = new TemporaryProject();
        var service = CreateLoadedService(project);
        var viewModel = new NodeEditorViewModel();
        viewModel.Load(null, null, service.Snapshot);
        viewModel.NodeName = "zz9";

        viewModel.RefreshPreviewCommand.Execute(null);

        Assert.Contains("include", viewModel.BirdConfPreviewText, StringComparison.Ordinal);
        Assert.False(viewModel.IsPreviewStale);
    }

    /// <summary>
    /// Preview builder is used when supplied.
    /// </summary>
    [Fact]
    public void PreviewBuilderIsUsedWhenSupplied()
    {
        using var project = new TemporaryProject();
        var service = CreateLoadedService(project);
        var viewModel = new NodeEditorViewModel();
        viewModel.Load(
            existing: null,
            identity: null,
            service.Snapshot);
        viewModel.NodeName = "zz9";

        var calls = 0;
        viewModel.PreviewBuilder = result =>
        {
            calls++;
            return new NodeEditorPreviewContent(
                "peer-preview",
                "blocks-preview:" + result.Configuration.Name,
                "bird-conf-preview",
                "builder-status");
        };
        viewModel.RefreshPreviewCommand.Execute(null);

        Assert.True(calls > 0);
        Assert.Equal("peer-preview", viewModel.PeerPreviewText);
        Assert.Contains("zz9", viewModel.BlocksPreviewText, StringComparison.Ordinal);
        Assert.Equal("bird-conf-preview", viewModel.BirdConfPreviewText);
        Assert.Equal("builder-status", viewModel.PreviewStatus);
        Assert.False(viewModel.IsPreviewStale);
    }

    /// <summary>
    /// Load does not mutate the snapshot configuration.
    /// </summary>
    [Fact]
    public void LoadDoesNotMutateTheSnapshotConfiguration()
    {
        using var project = new TemporaryProject();
        var service = CreateLoadedService(project);
        var existing = service.Snapshot!.Nodes["de1"];
        var sourceBefore = existing.Identity.Source;
        var ownIpBefore = existing.Identity.OwnIpv4;
        var baseUrlBefore = existing.Connection?.BaseUrl;

        var viewModel = new NodeEditorViewModel();
        viewModel.Load(existing, existing.Identity);

        Assert.Equal(sourceBefore, existing.Identity.Source);
        Assert.Equal(ownIpBefore, existing.Identity.OwnIpv4);
        Assert.Equal(baseUrlBefore, existing.Connection?.BaseUrl);
        Assert.Equal(NodeEditorMode.Edit, viewModel.Mode);
    }

    /// <summary>
    /// Creates loaded service.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <returns>The computed result.</returns>
    private static ProjectService CreateLoadedService(TemporaryProject project)
    {
        var service = new ProjectService();
        service.Import(TestPaths.RefsRoot, project.Root);
        return service;
    }
}
