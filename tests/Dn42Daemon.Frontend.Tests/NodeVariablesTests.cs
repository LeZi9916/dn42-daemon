using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for node variables.
    /// </summary>
    public sealed class NodeVariablesTests
    {
        /// <summary>
        /// Identity variables are editable and node name is derived.
        /// </summary>
        [Fact]
        public void IdentityVariablesAreEditableAndNodeNameIsDerived()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.Variables;
            var nodeName = viewModel.SelectedNodeName!;

            var ownIp = viewModel.Variables.Single(row =>
                row.IsIdentity && string.Equals(row.Name, "OWNIP", StringComparison.Ordinal));
            Assert.True(ownIp.IsEditable);
            Assert.False(ownIp.IsNameEditable);
            Assert.False(ownIp.IsCustom);

            var nodeNameRow = viewModel.Variables.Single(row => row.IsDerived);
            Assert.Equal("NODE_NAME", nodeNameRow.Name);
            Assert.False(nodeNameRow.IsEditable);
            Assert.Equal(nodeName, nodeNameRow.Value);
            Assert.True(viewModel.IdentityVariableCount > 0);
        }

        /// <summary>
        /// Editing identity variables updates identity and node id block.
        /// </summary>
        [Fact]
        public void EditingIdentityVariablesUpdatesIdentityAndNodeIdBlock()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.Variables;
            var nodeName = viewModel.SelectedNodeName!;

            var ownIp = viewModel.Variables.Single(row =>
                row.IsIdentity && string.Equals(row.Name, "OWNIP", StringComparison.Ordinal));
            ownIp.Value = "172.22.137.240";
            Assert.True(viewModel.IsDirty);

            viewModel.SaveCommand.Execute(null);

            Assert.False(viewModel.HasErrors, viewModel.ErrorText);
            Assert.False(viewModel.IsDirty);
            var configuration = session.Service.Snapshot!.Nodes[nodeName];
            Assert.Equal("172.22.137.240", configuration.Identity.OwnIpv4);
            var identityBlock = session.Service.Snapshot.NodeBlocks[nodeName].Blocks
                .Single(static block => block.Id == "node.id");
            Assert.Contains("172.22.137.240", identityBlock.Content, StringComparison.Ordinal);
        }

        /// <summary>
        /// Invalid identity values block save and keep the snapshot unchanged.
        /// </summary>
        [Fact]
        public void InvalidIdentityValuesBlockSaveAndKeepTheSnapshotUnchanged()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.Variables;
            var nodeName = viewModel.SelectedNodeName!;
            var before = session.Service.Snapshot!.Nodes[nodeName].Identity.OwnIpv4;

            var ownIp = viewModel.Variables.Single(row =>
                row.IsIdentity && string.Equals(row.Name, "OWNIP", StringComparison.Ordinal));
            ownIp.Value = "not-an-address";

            viewModel.SaveCommand.Execute(null);

            Assert.True(viewModel.HasErrors);
            Assert.Contains("节点 IPv4", viewModel.ErrorText, StringComparison.Ordinal);
            Assert.True(viewModel.IsDirty);
            Assert.Equal(before, session.Service.Snapshot.Nodes[nodeName].Identity.OwnIpv4);
        }

        /// <summary>
        /// Custom variables round trip to node id.
        /// </summary>
        [Fact]
        public void CustomVariablesRoundTripToNodeId()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.Variables;
            var nodeName = viewModel.SelectedNodeName!;

            viewModel.AddVariableCommand.Execute(null);
            var custom = viewModel.Variables.Last();
            custom.Name = "PEER_AS";
            custom.Value = "4242420002";
            Assert.True(viewModel.IsDirty);

            viewModel.SaveCommand.Execute(null);

            Assert.False(viewModel.HasErrors, viewModel.ErrorText);
            Assert.False(viewModel.IsDirty);
            var configuration = session.Service.Snapshot!.Nodes[nodeName];
            Assert.Equal("4242420002", configuration.Variables["PEER_AS"]);
            Assert.Equal("4242420002", configuration.Identity.ExtraDefines["PEER_AS"]);
            var identityBlock = session.Service.Snapshot.NodeBlocks[nodeName].Blocks
                .Single(static block => block.Id == "node.id");
            Assert.Contains("define PEER_AS = 4242420002;", identityBlock.Content, StringComparison.Ordinal);

            custom.RemoveCommand.Execute(null);
            Assert.True(viewModel.IsDirty);
            viewModel.SaveCommand.Execute(null);

            configuration = session.Service.Snapshot.Nodes[nodeName];
            Assert.DoesNotContain("PEER_AS", configuration.Variables.Keys);
            Assert.DoesNotContain("PEER_AS", configuration.Identity.ExtraDefines.Keys);
            identityBlock = session.Service.Snapshot.NodeBlocks[nodeName].Blocks
                .Single(static block => block.Id == "node.id");
            Assert.DoesNotContain("PEER_AS", identityBlock.Content, StringComparison.Ordinal);
        }

        /// <summary>
        /// Draft is preserved when switching nodes.
        /// </summary>
        [Fact]
        public void DraftIsPreservedWhenSwitchingNodes()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.Variables;
            var first = viewModel.SelectedNodeName!;
            viewModel.AddVariableCommand.Execute(null);
            var custom = viewModel.Variables.Last();
            custom.Name = "DRAFT_VALUE";
            custom.Value = "edge";

            var second = viewModel.NodeNames.First(name => !string.Equals(name, first, StringComparison.Ordinal));
            viewModel.SelectedNodeName = second;
            Assert.False(viewModel.IsDirty);

            viewModel.SelectedNodeName = first;
            Assert.True(viewModel.IsDirty);
            Assert.Contains(
                viewModel.Variables,
                row => row.IsCustom && row.Name == "DRAFT_VALUE" && row.Value == "edge");
        }

        /// <summary>
        /// Identity draft is preserved when switching nodes.
        /// </summary>
        [Fact]
        public void IdentityDraftIsPreservedWhenSwitchingNodes()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.Variables;
            var first = viewModel.SelectedNodeName!;
            var ownIp = viewModel.Variables.Single(row =>
                row.IsIdentity && string.Equals(row.Name, "OWNIP", StringComparison.Ordinal));
            ownIp.Value = "172.22.137.241";

            var second = viewModel.NodeNames.First(name => !string.Equals(name, first, StringComparison.Ordinal));
            viewModel.SelectedNodeName = second;
            Assert.False(viewModel.IsDirty);

            viewModel.SelectedNodeName = first;
            Assert.True(viewModel.IsDirty);
            Assert.Equal(
                "172.22.137.241",
                viewModel.Variables.Single(row =>
                    row.IsIdentity && string.Equals(row.Name, "OWNIP", StringComparison.Ordinal)).Value);
        }

        /// <summary>
        /// Invalid variable names block save.
        /// </summary>
        [Fact]
        public void InvalidVariableNamesBlockSave()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.Variables;
            var nodeName = viewModel.SelectedNodeName!;
            viewModel.AddVariableCommand.Execute(null);
            var custom = viewModel.Variables.Last();
            custom.Name = "BAD-NAME";
            custom.Value = "1";

            viewModel.SaveCommand.Execute(null);

            Assert.True(viewModel.HasErrors);
            Assert.True(viewModel.IsDirty);
            Assert.False(session.Service.Snapshot!.Nodes[nodeName].Variables.ContainsKey("BAD-NAME"));
        }

        /// <summary>
        /// Saving after delete removes the node directory.
        /// </summary>
        [Fact]
        public void SavingAfterDeleteRemovesTheNodeDirectory()
        {
            using var session = new FrontendTestSession();
            var deleted = session.Service.Snapshot!.Project.Nodes[0];
            var deletedPath = Path.Combine(session.ProjectRoot, "nodes", deleted);
            Assert.True(Directory.Exists(deletedPath));

            session.Service.DeleteNode(deleted);
            session.Service.Save();

            Assert.False(Directory.Exists(deletedPath));
            var reloaded = new Dn42Daemon.Frontend.Services.ProjectService();
            reloaded.Load(session.ProjectRoot);
            Assert.DoesNotContain(deleted, reloaded.Snapshot!.Project.Nodes);
        }

        /// <summary>
        /// Delete node removes the node and protects the last node.
        /// </summary>
        [Fact]
        public void DeleteNodeRemovesTheNodeAndProtectsTheLastNode()
        {
            using var session = new FrontendTestSession();
            var names = session.Service.Snapshot!.Project.Nodes.ToList();
            var deleted = names[0];
            session.Fleet.SelectedNode = session.Fleet.Nodes.Single(node => node.Name == deleted);

            session.Service.DeleteNode(deleted);

            Assert.DoesNotContain(deleted, session.Service.Snapshot.Project.Nodes);
            Assert.DoesNotContain(deleted, session.Service.Snapshot.Nodes.Keys);
            Assert.DoesNotContain(deleted, session.Service.Snapshot.NodeBlocks.Keys);
            Assert.True(session.Service.IsDirty);
            Assert.Equal(names.Count - 1, session.Fleet.Nodes.Count);

            while (session.Service.Snapshot.Project.Nodes.Count > 1)
            {
                session.Service.DeleteNode(session.Service.Snapshot.Project.Nodes[0]);
            }

            Assert.Throws<InvalidOperationException>(
                () => session.Service.DeleteNode(session.Service.Snapshot.Project.Nodes[0]));
        }
    }
}
