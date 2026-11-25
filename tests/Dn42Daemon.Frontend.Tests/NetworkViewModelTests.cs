using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for network view model.
    /// </summary>
    public sealed class NetworkViewModelTests
    {
        /// <summary>
        /// Load builds desired rows and secret status.
        /// </summary>
        [Fact]
        public void LoadBuildsDesiredRowsAndSecretStatus()
        {
            using var session = new FrontendTestSession();
            session.Service.UpdateNodeResources(
                "cn1",
                [Interface("dn42d0")],
                [WireGuardTunnel("wg0", "wg0-key")]);
            session.Network.Load(session.Service.Snapshot);
            session.Network.SelectedNodeName = "cn1";

            var interfaceRow = Assert.Single(session.Network.Interfaces);
            Assert.Equal("dn42d0", interfaceRow.Name);
            Assert.Equal("Dummy", interfaceRow.KindLabel);

            var tunnelRow = Assert.Single(session.Network.Tunnels);
            Assert.Equal("wg0", tunnelRow.Name);
            Assert.Contains("wg0-key", tunnelRow.SecretRefs, StringComparison.Ordinal);

            var secret = Assert.Single(session.Network.Secrets);
            Assert.Equal("wg0-key", secret.SecretId);
            Assert.True(secret.HasIssue);
            Assert.Contains("缺少值", session.Network.SecretSummary, StringComparison.Ordinal);
        }

        /// <summary>
        /// Saving secret clears the missing value warning.
        /// </summary>
        [Fact]
        public void SavingSecretClearsTheMissingValueWarning()
        {
            using var session = new FrontendTestSession();
            session.Service.UpdateNodeResources("cn1", [], [WireGuardTunnel("wg0", "wg0-key")]);
            session.Network.Load(session.Service.Snapshot);
            session.Network.SelectedNodeName = "cn1";

            session.Network.SelectedSecret = session.Network.Secrets[0];
            session.Network.SecretValueDraft = "c2VjcmV0LXZhbHVl";
            Assert.True(session.Network.SaveSecretCommand.CanExecute(null));
            session.Network.SaveSecretCommand.Execute(null);

            Assert.False(session.Network.HasError);
            var secret = Assert.Single(session.Network.Secrets);
            Assert.False(secret.HasIssue);
            Assert.True(secret.HasLocalValue);
            Assert.Empty(session.Network.SecretValueDraft);
        }

        /// <summary>
        /// Refresh compares live state with the desired resources.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RefreshComparesLiveStateWithTheDesiredResources()
        {
            using var session = new FrontendTestSession();
            session.Service.UpdateNodeResources(
                "cn1",
                [Interface("dn42d0")],
                [WireGuardTunnel("wg0", "wg0-key")]);
            session.Network.Load(session.Service.Snapshot);
            session.Network.SelectedNodeName = "cn1";
            session.Connection.State = FakeDaemonConnection.CreateState("cn1", 5);
            session.Connection.NetworkState = new NetworkStateResponse
            {
                Interfaces =
                [
                    new NetworkInterfaceState
                    {
                        Name = "dn42d0",
                        Kind = InterfaceKind.Dummy,
                        Exists = true,
                        Up = true,
                        Mtu = 1420,
                        Addresses = ["172.20.0.2/32"]
                    }
                ],
                Tunnels =
                [
                    new TunnelLiveState
                    {
                        Name = "wg0",
                        Kind = TunnelKind.WireGuard,
                        Exists = true,
                        Up = true,
                        Mtu = 1420,
                        Addresses = ["172.20.0.3/32"],
                        Peers =
                        [
                            new WireGuardPeerState
                            {
                                PublicKey = WireGuardKey(),
                                Endpoint = "203.0.113.1:51820",
                                LatestHandshake = "12 seconds ago",
                                TransferRx = 2048,
                                TransferTx = 1024,
                                AllowedIps = ["172.20.0.0/16"]
                            }
                        ]
                    }
                ]
            };

            await session.Network.RefreshCommand.ExecuteAsync(null);

            Assert.False(session.Network.HasError);
            Assert.True(session.Network.IsLiveLoaded);
            Assert.Equal("一致", session.Network.Interfaces[0].LiveStatus);
            Assert.Equal("一致", session.Network.Tunnels[0].LiveStatus);
            Assert.Single(session.Network.LiveInterfaces);
            var liveTunnel = Assert.Single(session.Network.LiveTunnels);
            Assert.True(liveTunnel.HasPeers);
            Assert.Equal("2.0 KB ↓ · 1.0 KB ↑", liveTunnel.Peers[0].TransferLabel);
            Assert.Contains("期望与实况一致", session.Network.LiveSummary, StringComparison.Ordinal);
        }

        /// <summary>
        /// Refresh reports missing interface as mismatch.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RefreshReportsMissingInterfaceAsMismatch()
        {
            using var session = new FrontendTestSession();
            session.Service.UpdateNodeResources("cn1", [Interface("dn42d0")], []);
            session.Network.Load(session.Service.Snapshot);
            session.Network.SelectedNodeName = "cn1";
            session.Connection.State = FakeDaemonConnection.CreateState("cn1", 5);
            session.Connection.NetworkState = new NetworkStateResponse();

            await session.Network.RefreshCommand.ExecuteAsync(null);

            var row = Assert.Single(session.Network.Interfaces);
            Assert.True(row.HasIssue);
            Assert.Equal("节点上不存在", row.LiveStatus);
        }

        /// <summary>
        /// Add interface writes through the project service.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task AddInterfaceWritesThroughTheProjectService()
        {
            using var session = new FrontendTestSession();
            session.Network.Load(session.Service.Snapshot);
            session.Network.SelectedNodeName = "cn1";
            session.ResourceEditor.InterfaceResult = Interface("dn42d1");

            await session.Network.AddInterfaceCommand.ExecuteAsync(null);

            var snapshot = session.Service.Snapshot;
            Assert.NotNull(snapshot);
            Assert.Contains(snapshot.Nodes["cn1"].Interfaces, static item => item.Name == "dn42d1");
            Assert.True(session.Service.IsDirty);
            Assert.Equal(1, session.ResourceEditor.InterfaceShown);
        }

        /// <summary>
        /// Delete interface requires confirmation.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DeleteInterfaceRequiresConfirmation()
        {
            using var session = new FrontendTestSession();
            session.Service.UpdateNodeResources("cn1", [Interface("dn42d0")], []);
            session.Network.Load(session.Service.Snapshot);
            session.Network.SelectedNodeName = "cn1";
            var row = session.Network.Interfaces[0];

            session.Dialogs.ConfirmResult = false;
            await row.DeleteCommand.ExecuteAsync(null);
            Assert.Single(session.Service.Snapshot!.Nodes["cn1"].Interfaces);

            session.Dialogs.ConfirmResult = true;
            await row.DeleteCommand.ExecuteAsync(null);
            Assert.Empty(session.Service.Snapshot!.Nodes["cn1"].Interfaces);
        }

        /// <summary>
        /// Reconcile triggers the daemon and refreshes live state.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ReconcileTriggersTheDaemonAndRefreshesLiveState()
        {
            using var session = new FrontendTestSession();
            session.Service.UpdateNodeResources("cn1", [Interface("dn42d0")], []);
            session.Network.Load(session.Service.Snapshot);
            session.Network.SelectedNodeName = "cn1";
            session.Connection.ReconcileResponse = new ReconcileResponse
            {
                Changed = true,
                ReconciledAt = DateTimeOffset.UtcNow,
                State = FakeDaemonConnection.CreateState("cn1", 6)
            };

            await session.Network.ReconcileCommand.ExecuteAsync(null);

            Assert.Equal(1, session.Connection.ReconcileCount);
            Assert.False(session.Network.HasError);
            Assert.Contains("对账", session.Network.StatusText, StringComparison.Ordinal);
        }

        /// <summary>
        /// Reconcile is disabled when the daemon does not implement it.
        /// </summary>
        [Fact]
        public void ReconcileIsDisabledWhenTheDaemonDoesNotImplementIt()
        {
            using var session = new FrontendTestSession();
            session.Service.UpdateNodeResources("cn1", [Interface("dn42d0")], []);
            session.Network.Load(session.Service.Snapshot);
            session.Network.SelectedNodeName = "cn1";
            session.Connection.UnsupportedEndpoints.Add(DaemonEndpoints.Reconcile);

            Assert.False(session.Network.ReconcileCommand.CanExecute(null));
            Assert.Contains("升级 daemon", session.Network.ReconcileButtonLabel, StringComparison.Ordinal);
        }

        /// <summary>
        /// Performs wire guard key.
        /// </summary>
        /// <returns>The resulting string.</returns>
        private static string WireGuardKey()
        {
            return Convert.ToBase64String(Enumerable.Range(1, 32).Select(static index => (byte)index).ToArray());
        }

        /// <summary>
        /// Performs interface.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The computed result.</returns>
        private static InterfaceDesired Interface(string name)
        {
            return new InterfaceDesired
            {
                Id = name,
                Name = name,
                Kind = InterfaceKind.Dummy,
                DesiredState = DesiredPresence.Up,
                Mtu = 1420,
                Addresses = [new InterfaceAddress { Cidr = "172.20.0.2/32" }]
            };
        }

        /// <summary>
        /// Performs wire guard tunnel.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="secretId">The secret id.</param>
        /// <returns>The computed result.</returns>
        private static TunnelDesired WireGuardTunnel(string name, string secretId)
        {
            return new TunnelDesired
            {
                Id = name,
                Name = name,
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Up,
                Mtu = 1420,
                Addresses = ["172.20.0.3/32"],
                WireGuard = new WireGuardSettings
                {
                    ListenPort = 51820,
                    PrivateKeyRef = secretId,
                    Peers =
                    [
                        new WireGuardPeer
                        {
                            PublicKey = WireGuardKey(),
                            Endpoint = "203.0.113.1:51820",
                            AllowedIps = ["172.20.0.0/16"]
                        }
                    ]
                }
            };
        }
    }
}
