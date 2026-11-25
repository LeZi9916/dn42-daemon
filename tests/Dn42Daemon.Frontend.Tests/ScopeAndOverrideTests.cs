using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for scope and override.
    /// </summary>
    public sealed class ScopeAndOverrideTests
    {
        /// <summary>
        /// Scope filter labels match the ui.
        /// </summary>
        [Fact]
        public void ScopeFilterLabelsMatchTheUi()
        {
            Assert.Equal(
                ["显示全部", "仅显示节点", "仅显示全局"],
                ScopeFilterOption.Options.Select(static option => option.Label));
        }

        /// <summary>
        /// Bird blocks filters by scope.
        /// </summary>
        [Fact]
        public void BirdBlocksFiltersByScope()
        {
            using var session = new FrontendTestSession();
            var nodeFilter = ScopeFilterOption.Options.Single(option => option.Value == BlockScopeFilter.Node);
            var globalFilter = ScopeFilterOption.Options.Single(option => option.Value == BlockScopeFilter.Global);

            session.Blocks.SelectedScopeFilter = nodeFilter;
            Assert.Contains(session.Blocks.VisibleBlocks, static row => row.IsNode);
            Assert.All(session.Blocks.VisibleBlocks, static row => Assert.True(row.IsNode));
            Assert.DoesNotContain(session.Blocks.VisibleBlocks, static row => row.IsGlobal);

            session.Blocks.SelectedScopeFilter = globalFilter;
            Assert.Contains(session.Blocks.VisibleBlocks, static row => row.IsGlobal);
            Assert.All(session.Blocks.VisibleBlocks, static row => Assert.True(row.IsGlobal));
            Assert.DoesNotContain(session.Blocks.VisibleBlocks, static row => row.IsNode);
        }

        /// <summary>
        /// Peers filters by scope and keeps search.
        /// </summary>
        [Fact]
        public void PeersFiltersByScopeAndKeepsSearch()
        {
            using var session = new FrontendTestSession();
            session.Peers.AddPeerCommand.Execute(null);
            var added = session.Peers.SelectedPeer!;
            var globalFilter = ScopeFilterOption.Options.Single(option => option.Value == BlockScopeFilter.Global);
            var nodeFilter = ScopeFilterOption.Options.Single(option => option.Value == BlockScopeFilter.Node);

            session.Peers.SelectedScopeFilter = globalFilter;
            Assert.All(session.Peers.VisiblePeers, static peer => Assert.True(peer.IsGlobal));

            session.Peers.SelectedScopeFilter = nodeFilter;
            Assert.All(session.Peers.VisiblePeers, static peer => Assert.False(peer.IsGlobal));
            Assert.Contains(session.Peers.VisiblePeers, peer => ReferenceEquals(peer, added));

            session.Peers.SearchText = added.Name;
            Assert.All(session.Peers.VisiblePeers, peer =>
                Assert.Contains(added.Name, peer.Name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Global peer can be disabled for only the selected node.
        /// </summary>
        [Fact]
        public void GlobalPeerCanBeDisabledForOnlyTheSelectedNode()
        {
            using var session = new FrontendTestSession();
            var peer = session.Peers.Peers.First(static candidate => candidate.IsGlobal);
            session.Peers.SelectedPeer = peer;
            Assert.True(session.Peers.CanToggleSelectedGlobalForNode);

            session.Peers.SelectedGlobalDisabledForNode = true;

            var nodeSet = session.Service.Snapshot!.NodeBlocks[session.Blocks.SelectedNodeName!];
            Assert.Contains(peer.Block.Id, nodeSet.DisabledGlobalBlockIds);
            Assert.True(peer.Block.IsDisabledForSelectedNode);
            Assert.Equal("本节点停用", peer.StateText);
            Assert.True(session.Service.IsDirty);

            session.Peers.SelectedGlobalDisabledForNode = false;
            Assert.DoesNotContain(peer.Block.Id, nodeSet.DisabledGlobalBlockIds);
            Assert.False(peer.Block.IsDisabledForSelectedNode);
        }

        /// <summary>
        /// Global block can be disabled for only the selected node.
        /// </summary>
        [Fact]
        public void GlobalBlockCanBeDisabledForOnlyTheSelectedNode()
        {
            using var session = new FrontendTestSession();
            var block = session.Blocks.Blocks.First(static candidate => candidate.IsGlobal);
            session.Blocks.SelectedBlock = block;
            Assert.True(session.Blocks.CanOverrideSelectedGlobal);

            session.Blocks.IsSelectedGlobalForNodeDisabled = true;

            var nodeSet = session.Service.Snapshot!.NodeBlocks[session.Blocks.SelectedNodeName!];
            Assert.Contains(block.Id, nodeSet.DisabledGlobalBlockIds);
            Assert.True(block.IsDisabledForSelectedNode);
            Assert.Equal("本节点停用", block.StateText);

            session.Blocks.IsSelectedGlobalForNodeDisabled = false;
            Assert.DoesNotContain(block.Id, nodeSet.DisabledGlobalBlockIds);
            Assert.False(block.IsDisabledForSelectedNode);
        }

        /// <summary>
        /// Global block can be disabled for every node.
        /// </summary>
        [Fact]
        public void GlobalBlockCanBeDisabledForEveryNode()
        {
            using var session = new FrontendTestSession();
            var peer = session.Peers.Peers.First(static candidate => candidate.IsGlobal);

            peer.Block.Enabled = false;

            Assert.True(peer.Block.IsGloballyDisabled);
            Assert.Equal("全局停用", peer.StateText);
            Assert.True(session.Service.IsDirty);

            peer.Block.Enabled = true;
            Assert.False(peer.Block.IsGloballyDisabled);
        }

        /// <summary>
        /// Peer editor can disable global peer for every node.
        /// </summary>
        [Fact]
        public void PeerEditorCanDisableGlobalPeerForEveryNode()
        {
            using var session = new FrontendTestSession();
            var peer = session.Peers.Peers.First(static candidate => candidate.IsGlobal);
            session.Peers.SelectedPeer = peer;

            session.Peers.Editor.Enabled = false;
            session.Peers.Editor.ApplyCommand.Execute(null);

            Assert.False(session.Peers.Editor.HasErrors);
            Assert.False(peer.Block.Enabled);
            Assert.True(peer.Block.IsGloballyDisabled);
            Assert.Equal("全局停用", peer.StateText);
        }
    }
}
