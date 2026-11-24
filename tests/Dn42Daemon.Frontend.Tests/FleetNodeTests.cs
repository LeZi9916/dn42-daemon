using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class FleetNodeTests
    {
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
