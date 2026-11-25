using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for fleet node.
    /// </summary>
    public sealed class FleetNodeTests
    {
        /// <summary>
        /// Fleet row can connect and disconnect its node.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task FleetRowCanConnectAndDisconnectItsNode()
        {
            using var session = new FrontendTestSession();
            var keyPath = Path.Combine(session.ProjectRoot, "fixture-id-ed25519");
            await File.WriteAllTextAsync(keyPath, "not-a-real-key");
            var nodeName = session.Fleet.Nodes.Last().Name;
            var existing = session.Service.Snapshot!.Nodes[nodeName];
            session.Service.Snapshot.Nodes[nodeName] = new NodeConfiguration
            {
                Name = nodeName,
                Identity = existing.Identity,
                Connection = new NodeConnectionSettings
                {
                    BaseUrl = "http://127.0.0.1:8787/",
                    AuthenticationMethod = Dn42Daemon.Contracts.Protocol.AuthenticationMethod.Ssh,
                    PinnedPgpFingerprint = "0123456789ABCDEF0123456789ABCDEF01234567",
                    ClientSshPrivateKeyPath = keyPath,
                    ClientSshPrincipal = "admin@example"
                }
            };
            session.Fleet.Load(session.Service.Snapshot);
            var row = session.Fleet.Nodes.Single(node => node.Name == nodeName);

            Assert.False(row.IsConnected);
            Assert.True(row.ConnectCommand.CanExecute(null));
            await row.ConnectCommand.ExecuteAsync(null);

            Assert.True(row.IsConnected);
            Assert.True(session.Connection.IsNodeConnected(nodeName));
            Assert.True(row.DisconnectCommand.CanExecute(null));

            await row.DisconnectCommand.ExecuteAsync(null);

            Assert.False(row.IsConnected);
            Assert.False(session.Connection.IsNodeConnected(nodeName));
        }

        /// <summary>
        /// Fleet delete requires confirmation and protects the last node.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task FleetDeleteRequiresConfirmationAndProtectsTheLastNode()
        {
            using var session = new FrontendTestSession();
            var deleted = session.Fleet.SelectedNode!.Name;
            session.Dialogs.ConfirmResult = false;
            await session.Fleet.DeleteNodeCommand.ExecuteAsync(null);
            Assert.Contains(deleted, session.Service.Snapshot!.Project.Nodes);

            session.Dialogs.ConfirmResult = true;
            await session.Fleet.DeleteNodeCommand.ExecuteAsync(null);
            Assert.DoesNotContain(deleted, session.Service.Snapshot.Project.Nodes);
            Assert.True(session.Fleet.Nodes.Count > 0);

            while (session.Service.Snapshot.Project.Nodes.Count > 1)
            {
                session.Service.DeleteNode(session.Service.Snapshot.Project.Nodes[0]);
            }

            session.Fleet.Load(session.Service.Snapshot);
            Assert.Single(session.Fleet.Nodes);
            Assert.False(session.Fleet.DeleteNodeCommand.CanExecute(null));
        }

        /// <summary>
        /// Fleet can add and edit a node through the editor service.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task FleetCanAddAndEditANodeThroughTheEditorService()
        {
            using var session = new FrontendTestSession();
            var configuration = new NodeConfiguration
            {
                Name = "test9",
                Identity = new NodeIdentity
                {
                    Source = IdentitySource.Form,
                    InternalAsn = 4242420009,
                    NodeId = 9,
                    OwnIpv4 = "192.0.2.9",
                    OwnIpv6 = "fd00::9"
                },
                Variables = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["PEER_AS"] = "4242420009"
                }
            };
            session.NodeEditorService.Result = new NodeEditorResult
            {
                Mode = NodeEditorMode.Create,
                OriginalName = string.Empty,
                Configuration = configuration
            };

            await session.Fleet.AddNodeCommand.ExecuteAsync(null);

            Assert.Contains("test9", session.Service.Snapshot!.Project.Nodes);
            Assert.True(session.Service.Snapshot.Nodes.ContainsKey("test9"));
            Assert.True(session.Service.Snapshot.NodeBlocks.ContainsKey("test9"));
            Assert.Contains(session.Fleet.Nodes, node => node.Name == "test9");
            Assert.True(session.Service.IsDirty);

            session.Fleet.SelectedNode = session.Fleet.Nodes.Single(node => node.Name == "test9");
            session.NodeEditorService.Result = new NodeEditorResult
            {
                Mode = NodeEditorMode.Edit,
                OriginalName = "test9",
                Configuration = new NodeConfiguration
                {
                    Name = "test9",
                    Identity = new NodeIdentity
                    {
                        Source = IdentitySource.Form,
                        InternalAsn = 4242420019,
                        NodeId = 19,
                        OwnIpv4 = "192.0.2.19",
                        OwnIpv6 = "fd00::19"
                    }
                }
            };

            await session.Fleet.EditNodeCommand.ExecuteAsync(null);

            Assert.Equal(4242420019u, session.Service.Snapshot.Nodes["test9"].Identity.InternalAsn);
            Assert.Contains(
                session.Service.Snapshot.NodeBlocks["test9"].Blocks,
                block => block.Id == "node.id");
        }
    }
}
