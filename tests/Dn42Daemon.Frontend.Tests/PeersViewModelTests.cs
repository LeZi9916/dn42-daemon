using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Contains unit tests for peers view model.
/// </summary>
public sealed class PeersViewModelTests
{
    /// <summary>
    /// Lists bgp peers from global protocol blocks.
    /// </summary>
    [Fact]
    public void ListsBgpPeersFromGlobalProtocolBlocks()
    {
        using var session = new FrontendTestSession();

        Assert.NotEmpty(session.Peers.Peers);
        Assert.Contains(
            session.Peers.Peers,
            peer => string.Equals(peer.Name, "DN42_ROUTE_COLLECTOR_v4", StringComparison.Ordinal));
        Assert.Contains(session.Peers.Peers, static peer => peer.IsManaged);
    }

    /// <summary>
    /// Add peer creates managed block and marks project dirty.
    /// </summary>
    [Fact]
    public void AddPeerCreatesManagedBlockAndMarksProjectDirty()
    {
        using var session = new FrontendTestSession();
        var before = session.Peers.Peers.Count;

        session.Peers.AddPeerCommand.Execute(null);

        Assert.Equal(before + 1, session.Peers.Peers.Count);
        Assert.NotNull(session.Peers.SelectedPeer);
        Assert.True(session.Peers.SelectedPeer!.IsManaged);
        Assert.Equal("peer_1", session.Peers.SelectedPeer.Name);
        Assert.True(session.Service.IsDirty);
        Assert.Contains(
            session.Blocks.Blocks,
            block => string.Equals(block.Id, session.Peers.SelectedPeer.Block.Id, StringComparison.Ordinal));
    }

    /// <summary>
    /// Applying editor writes peer block content.
    /// </summary>
    [Fact]
    public void ApplyingEditorWritesPeerBlockContent()
    {
        using var session = new FrontendTestSession();
        session.Peers.AddPeerCommand.Execute(null);

        var editor = session.Peers.Editor;
        editor.RemoteAddress = "198.51.100.10";
        editor.RemoteAs = "4242420010";
        editor.ApplyCommand.Execute(null);

        Assert.False(editor.HasErrors);
        Assert.Contains("neighbor 198.51.100.10 as 4242420010;", session.Peers.SelectedPeer!.Block.Content, StringComparison.Ordinal);
        Assert.Equal("198.51.100.10", session.Peers.SelectedPeer.RemoteAddress);
    }

    /// <summary>Applies edits to an imported scoped peer through the structured editor.</summary>
    [Fact]
    public void ImportedScopedExternalPeerCanBeEditedAndApplied()
    {
        using var session = new FrontendTestSession();
        var blocks = session.Service.Snapshot!.NodeBlocks["cn1"].Blocks;
        blocks.Add(new BirdBlockDefinition
        {
            Id = "test-internal-template",
            Title = "TEST_SCOPED_INTERNAL",
            Kind = BirdBlockKind.Template,
            Content = "template bgp TEST_SCOPED_INTERNAL { local as 4242420001; ipv6 { import all; export none; }; }"
        });
        blocks.Add(new BirdBlockDefinition
        {
            Id = "test-link-local",
            Title = "iBGP_CN_GD",
            Kind = BirdBlockKind.Protocol,
            Content = """
                protocol bgp iBGP_CN_GD from TEST_SCOPED_INTERNAL {
                    neighbor fe80::3377:1%'eth1' external;

                    source address fe80::3377:2;
                }
                """
        });
        session.Blocks.Load(session.Service.Snapshot);
        session.Blocks.SelectedNodeName = "cn1";
        session.Peers.RebuildPeers();
        session.Peers.SelectedPeer = Assert.Single(session.Peers.Peers, peer => peer.Name == "iBGP_CN_GD");

        var editor = session.Peers.Editor;
        Assert.True(editor.IsManaged);
        Assert.Equal("4242420001", session.Peers.Details.LocalAsText);
        Assert.Contains("import all", session.Peers.Details.Ipv6ChannelText, StringComparison.Ordinal);
        Assert.Contains("4242420001", editor.InheritedSettingsText, StringComparison.Ordinal);
        Assert.Empty(editor.LocalAs);
        Assert.Equal("fe80::3377:1%'eth1'", editor.RemoteAddress);
        Assert.Equal("external", editor.RemoteAs);
        Assert.Equal("fe80::3377:2", editor.SourceAddress);

        editor.Description = "Scoped uplink";
        editor.ApplyCommand.Execute(null);

        Assert.False(editor.HasErrors, string.Join(" | ", editor.Issues.Select(issue => issue.Message)));
        var updated = Assert.Single(blocks, block => block.Id == "test-link-local");
        Assert.Contains("neighbor fe80::3377:1%'eth1' external;", updated.Content, StringComparison.Ordinal);
        Assert.Contains("source address fe80::3377:2;", updated.Content, StringComparison.Ordinal);
        Assert.Contains("description \"Scoped uplink\";", updated.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("local as", updated.Content, StringComparison.Ordinal);
    }

    /// <summary>Refreshes inherited settings when the active template is disabled and reenabled.</summary>
    [Fact]
    public void RefreshesTemplateSettingsWithoutReplacingDraftFields()
    {
        using var session = new FrontendTestSession();
        session.Blocks.SelectedNodeName = "cn1";
        var templateKey = session.Blocks.AddBlock(BirdBlockKind.Template, "inheritance test", """
            template bgp test_defaults { local as 65000; neighbor 192.0.2.10 as 65001; }
            """)!.Key;
        session.Blocks.AddBlock(BirdBlockKind.Peer, "inherited peer", "protocol bgp inherited from test_defaults { }");
        var template = Assert.Single(session.Blocks.Blocks, block => block.Key == templateKey);
        session.Peers.SelectedPeer = Assert.Single(session.Peers.Peers, peer => peer.Name == "inherited");
        session.Peers.Editor.Description = "unsaved draft";

        Assert.Equal("192.0.2.10", session.Peers.SelectedPeer.RemoteAddress);
        Assert.Contains("65001", session.Peers.Editor.InheritedSettingsText, StringComparison.Ordinal);
        template.Enabled = false;

        Assert.Equal("—", session.Peers.SelectedPeer.RemoteAddress);
        Assert.Empty(session.Peers.Editor.InheritedSettingsText);
        Assert.Equal("unsaved draft", session.Peers.Editor.Description);
        Assert.Equal("test_defaults", session.Peers.Editor.Template);

        template.Enabled = true;
        Assert.Equal("65001", session.Peers.Details.RemoteAsText);
    }

    /// <summary>Applies edits through the real Peer form without normalizing unedited settings.</summary>
    [Fact]
    public void EditingPeerFormPreservesBfdAndExplicitOffOverrides()
    {
        using var session = new FrontendTestSession();
        var blocks = session.Service.Snapshot!.NodeBlocks["cn1"].Blocks;
        const string input = """
            protocol bgp preserve_form {
                local as 65000;
                neighbor 192.0.2.2 port 1179 as 65002 external;
                bfd graceful;
                passive off;
                hold time (30 + 60);
                ipv4 {
                    import table on;
                    import none;
                };
                description "old";
            }
            """;
        blocks.Add(new BirdBlockDefinition
        {
            Id = "preserve-form",
            Title = "preserve_form",
            Kind = BirdBlockKind.Peer,
            Content = input
        });
        session.Blocks.Load(session.Service.Snapshot);
        session.Blocks.SelectedNodeName = "cn1";
        session.Peers.RebuildPeers();
        session.Peers.SelectedPeer = Assert.Single(session.Peers.Peers, peer => peer.Name == "preserve_form");

        var editor = session.Peers.Editor;
        Assert.Equal("(30 + 60)", editor.HoldTime);
        Assert.Equal("none", editor.Ipv4Import);
        editor.Description = "new";
        editor.ApplyCommand.Execute(null);

        Assert.False(editor.HasErrors, string.Join(" | ", editor.Issues.Select(issue => issue.Message)));
        Assert.Equal(input.Replace("description \"old\";", "description \"new\";", StringComparison.Ordinal),
            Assert.Single(blocks, block => block.Id == "preserve-form").Content);
    }

    /// <summary>
    /// Invalid peer is not applied.
    /// </summary>
    [Fact]
    public void InvalidPeerIsNotApplied()
    {
        using var session = new FrontendTestSession();
        session.Peers.AddPeerCommand.Execute(null);
        var peer = session.Peers.SelectedPeer!;
        var original = peer.Block.Content;

        session.Peers.Editor.RemoteAddress = "not-an-address";
        session.Peers.Editor.ApplyCommand.Execute(null);

        Assert.True(session.Peers.Editor.HasErrors);
        Assert.Equal(original, peer.Block.Content);
    }

    /// <summary>
    /// Open in blocks raises block request.
    /// </summary>
    [Fact]
    public void OpenInBlocksRaisesBlockRequest()
    {
        using var session = new FrontendTestSession();
        BlockRowViewModel? requested = null;
        session.Peers.OpenBlockRequested += block => requested = block;

        session.Peers.OpenInBlocksCommand.Execute(null);

        Assert.Same(session.Peers.SelectedPeer!.Block, requested);
    }

    /// <summary>
    /// Delete peer removes block.
    /// </summary>
    [Fact]
    public void DeletePeerRemovesBlock()
    {
        using var session = new FrontendTestSession();
        session.Peers.AddPeerCommand.Execute(null);
        var count = session.Peers.Peers.Count;
        var peerName = session.Peers.SelectedPeer!.Name;

        session.Peers.Editor.RequestDeleteCommand.Execute(null);
        session.Peers.Editor.ConfirmDeleteCommand.Execute(null);

        Assert.Equal(count - 1, session.Peers.Peers.Count);
        Assert.DoesNotContain(session.Peers.Peers, peer => string.Equals(peer.Name, peerName, StringComparison.Ordinal));
    }

    /// <summary>
    /// Refresh sessions maps protocol state.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RefreshSessionsMapsProtocolState()
    {
        using var session = new FrontendTestSession();
        session.Peers.AddPeerCommand.Execute(null);
        var peer = session.Peers.SelectedPeer!;
        session.Connection.Protocols.Add(new BirdProtocolRow
        {
            Name = peer.Name,
            Proto = "BGP",
            State = "up",
            Since = "2026-01-01 00:00:00",
            Info = "Established"
        });

        await session.Peers.RefreshSessionsCommand.ExecuteAsync(null);

        Assert.True(peer.IsEstablished);
        Assert.Equal("Established", peer.StateText);
        Assert.Contains("2026-01-01", peer.SinceText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Changing node rebuilds peer list.
    /// </summary>
    [Fact]
    public void ChangingNodeRebuildsPeerList()
    {
        using var session = new FrontendTestSession();
        var firstNode = session.Blocks.SelectedNodeName;
        var nextNode = session.Fleet.Nodes.First(node => node.Name != firstNode);

        session.Blocks.SelectedNodeName = nextNode.Name;

        Assert.Equal(nextNode.Name, session.Peers.NodeName);
        Assert.NotEmpty(session.Peers.Peers);
        Assert.Contains(session.Peers.Peers, static peer => peer.IsGlobal);
    }

    /// <summary>
    /// Sidebar details show peer information and generated protocol.
    /// </summary>
    [Fact]
    public void SidebarDetailsShowPeerInformationAndGeneratedProtocol()
    {
        using var session = new FrontendTestSession();
        session.Peers.AddPeerCommand.Execute(null);
        var peer = session.Peers.SelectedPeer!;

        var details = session.Peers.Details;

        Assert.True(details.HasPeer);
        Assert.True(details.IsManaged);
        Assert.Equal(peer.Name, details.NameText);
        Assert.Equal(peer.Block.Id, details.BlockIdText);
        Assert.Equal("启用", details.EnabledText);
        Assert.False(details.HasProtocolError, details.ProtocolStatusText);
        Assert.Contains("protocol bgp " + peer.Name, details.ProtocolText, StringComparison.Ordinal);
        Assert.Contains("192.0.2.1", details.ProtocolText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Details render protocol with node variables but keep the block source unchanged.
    /// </summary>
    [Fact]
    public void DetailsRenderProtocolWithNodeVariablesButKeepTheBlockSourceUnchanged()
    {
        using var session = new FrontendTestSession();
        session.Variables.AddVariableCommand.Execute(null);
        var variable = session.Variables.Variables.Last();
        variable.Name = "PEER_IP";
        variable.Value = "198.51.100.9";
        session.Variables.SaveCommand.Execute(null);
        Assert.False(session.Variables.HasErrors, session.Variables.ErrorText);

        session.Peers.RebuildPeers();
        session.Peers.AddPeerCommand.Execute(null);
        var editor = session.Peers.Editor;
        editor.RemoteAddress = "{{PEER_IP}}";
        editor.RemoteAs = "4242420009";
        editor.ApplyCommand.Execute(null);

        Assert.False(editor.HasErrors, editor.StatusMessage);
        Assert.Contains("{{PEER_IP}}", session.Peers.SelectedPeer!.Block.Content, StringComparison.Ordinal);
        Assert.Contains("198.51.100.9", session.Peers.Details.ProtocolText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Editor protocol preview tracks the draft.
    /// </summary>
    [Fact]
    public void EditorProtocolPreviewTracksTheDraft()
    {
        using var session = new FrontendTestSession();
        session.Peers.AddPeerCommand.Execute(null);
        var editor = session.Peers.Editor;
        var original = session.Peers.SelectedPeer!.Block.Content;

        editor.RemoteAddress = "198.51.100.77";
        editor.RemoteAs = "4242420077";

        Assert.Contains("198.51.100.77", editor.ProtocolPreviewText, StringComparison.Ordinal);
        Assert.DoesNotContain("198.51.100.77", original, StringComparison.Ordinal);
        Assert.False(editor.HasProtocolPreviewError, editor.ProtocolPreviewStatus);
    }

    /// <summary>
    /// Edit peer command opens the editor window.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task EditPeerCommandOpensTheEditorWindow()
    {
        using var session = new FrontendTestSession();
        session.Peers.AddPeerCommand.Execute(null);

        await session.Peers.EditPeerCommand.ExecuteAsync(null);

        Assert.Equal(1, session.PeerEditorService.ShowCount);
    }

    /// <summary>
    /// Raw peer details show the block source instead of protocol.
    /// </summary>
    [Fact]
    public void RawPeerDetailsShowTheBlockSourceInsteadOfProtocol()
    {
        using var session = new FrontendTestSession();
        var raw = session.Peers.Peers.FirstOrDefault(static peer => peer.IsRaw);
        if (raw is null)
        {
            return;
        }

        session.Peers.SelectedPeer = raw;

        Assert.True(session.Peers.Details.HasPeer);
        Assert.True(session.Peers.Details.IsRaw);
        Assert.Equal(raw.Block.Content, session.Peers.Details.RawContentText);
    }
}
