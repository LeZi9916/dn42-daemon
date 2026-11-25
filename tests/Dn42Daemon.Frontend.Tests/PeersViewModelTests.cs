using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class PeersViewModelTests
    {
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

        [Fact]
        public void OpenInBlocksRaisesBlockRequest()
        {
            using var session = new FrontendTestSession();
            BlockRowViewModel? requested = null;
            session.Peers.OpenBlockRequested += block => requested = block;

            session.Peers.OpenInBlocksCommand.Execute(null);

            Assert.Same(session.Peers.SelectedPeer!.Block, requested);
        }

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

        [Fact]
        public async Task EditPeerCommandOpensTheEditorWindow()
        {
            using var session = new FrontendTestSession();
            session.Peers.AddPeerCommand.Execute(null);

            await session.Peers.EditPeerCommand.ExecuteAsync(null);

            Assert.Equal(1, session.PeerEditorService.ShowCount);
        }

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
}
