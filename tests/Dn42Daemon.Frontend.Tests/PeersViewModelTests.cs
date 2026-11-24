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
    }
}
