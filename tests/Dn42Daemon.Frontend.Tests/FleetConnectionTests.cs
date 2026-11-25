using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for fleet connection.
    /// </summary>
    public sealed class FleetConnectionTests
    {
        /// <summary>
        /// Fleet connects and disconnects the selected node.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task FleetConnectsAndDisconnectsTheSelectedNode()
        {
            using var session = new FrontendTestSession();
            var keyPath = Path.Combine(session.ProjectRoot, "fixture-id-ed25519");
            await File.WriteAllTextAsync(keyPath, "not-a-real-key");
            var nodeName = session.Blocks.SelectedNodeName!;
            var existing = session.Service.Snapshot!.Nodes[nodeName];
            session.Service.Snapshot.Nodes[nodeName] = new NodeConfiguration
            {
                Name = nodeName,
                Identity = existing.Identity,
                Connection = new NodeConnectionSettings
                {
                    BaseUrl = "http://127.0.0.1:8787/",
                    AuthenticationMethod = AuthenticationMethod.Ssh,
                    PinnedPgpFingerprint = "0123456789ABCDEF0123456789ABCDEF01234567",
                    ClientSshPrivateKeyPath = keyPath,
                    ClientSshPrincipal = "admin@example"
                },
                Variables = new Dictionary<string, string>(StringComparer.Ordinal)
            };
            session.Fleet.Load(session.Service.Snapshot);
            session.Fleet.SelectedNode = session.Fleet.Nodes.Single(node => node.Name == nodeName);

            Assert.True(session.Fleet.Connection.CanConnect, session.Fleet.Connection.ErrorText);
            await session.Fleet.Connection.ConnectCommand.ExecuteAsync(null);

            Assert.True(session.Connection.IsNodeConnected(nodeName));
            Assert.True(session.Fleet.Connection.IsConnected);

            await session.Fleet.Connection.DisconnectCommand.ExecuteAsync(null);
            Assert.False(session.Connection.IsNodeConnected(nodeName));
        }
    }
}
