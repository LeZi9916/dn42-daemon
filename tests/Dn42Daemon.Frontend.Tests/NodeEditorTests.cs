using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for node editor.
    /// </summary>
    public sealed class NodeEditorTests
    {
        /// <summary>
        /// Create mode builds configuration with default connection.
        /// </summary>
        [Fact]
        public void CreateModeBuildsConfigurationWithDefaultConnection()
        {
            using var project = new TemporaryProject();
            var settings = CreateSettings();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            viewModel.NodeName = "zz9";

            var built = viewModel.TryBuild(out var result, out var errors);

            Assert.True(built, string.Join(Environment.NewLine, errors));
            Assert.NotNull(result);
            Assert.Equal(NodeEditorMode.Create, result!.Mode);
            Assert.Equal(string.Empty, result.OriginalName);
            Assert.Equal("zz9", result.Configuration.Name);
            Assert.Equal(IdentitySource.Form, result.Configuration.Identity.Source);
            Assert.NotNull(result.Configuration.Connection);
            Assert.Equal(ConnectionProfileModel.DefaultBaseUrl, result.Configuration.Connection!.BaseUrl);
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
            var settings = CreateSettings();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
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
        /// Direct connection validates url fingerprint and key paths.
        /// </summary>
        [Fact]
        public void DirectConnectionValidatesUrlFingerprintAndKeyPaths()
        {
            using var project = new TemporaryProject();
            var settings = CreateSettings();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            viewModel.NodeName = "zz9";
            viewModel.BaseUrl = "ftp://example.com";
            viewModel.PinnedPgpFingerprint = "xyz";
            viewModel.ClientPgpSecretKeyPath = "relative/key.asc";
            viewModel.PinnedPgpPublicKeyArmored = "not a PGP key";

            Assert.False(viewModel.TryBuild(out _, out var errors));
            Assert.Contains(errors, error => error.Contains("节点地址", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("PGP 指纹", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("PGP 公钥", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("绝对路径", StringComparison.Ordinal));
        }

        /// <summary>
        /// Tunnel connection validates ports host and user.
        /// </summary>
        [Fact]
        public void TunnelConnectionValidatesPortsHostAndUser()
        {
            using var project = new TemporaryProject();
            var settings = CreateSettings();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            viewModel.NodeName = "zz9";
            viewModel.UseSshTunnel = true;
            viewModel.SshPortText = "70000";
            viewModel.RemotePortText = "0";

            Assert.False(viewModel.TryBuild(out _, out var errors));
            Assert.Contains(errors, error => error.Contains("SSH 端口", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("远程 daemon 端口", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("SSH 主机", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("SSH 用户名", StringComparison.Ordinal));
        }

        /// <summary>
        /// Unused ssh port does not block saving when tunnel is disabled.
        /// </summary>
        [Fact]
        public void UnusedSshPortDoesNotBlockSavingWhenTunnelIsDisabled()
        {
            using var project = new TemporaryProject();
            var settings = CreateSettings();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            viewModel.NodeName = "zz9";
            viewModel.SshPortText = "not-a-port";
            viewModel.RemotePortText = string.Empty;

            Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
            Assert.NotNull(result!.Configuration.Connection);
            Assert.Equal(ConnectionProfileModel.DefaultSshPort, result.Configuration.Connection!.SshPort);
            Assert.Equal(ConnectionProfileModel.DefaultRemotePort, result.Configuration.Connection.RemotePort);
        }

        /// <summary>
        /// Fingerprint is normalized and blank client keys inherit settings.
        /// </summary>
        [Fact]
        public void FingerprintIsNormalizedAndBlankClientKeysInheritSettings()
        {
            using var project = new TemporaryProject();
            var defaultKeyPath = Path.Combine(project.Root, "keys", "node.asc");
            var settings = CreateSettings(defaultKeyPath);
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            viewModel.NodeName = "zz9";
            viewModel.PinnedPgpFingerprint = "01:23:45:67:89:ab:cd:ef:01:23:45:67:89:ab:cd:ef:01:23:45:67";

            Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
            Assert.NotNull(result!.Configuration.Connection);
            Assert.Equal(
                "0123456789ABCDEF0123456789ABCDEF01234567",
                result.Configuration.Connection!.PinnedPgpFingerprint);
            Assert.Equal(string.Empty, result.Configuration.Connection.ClientPgpSecretKeyPath);
            Assert.Contains(defaultKeyPath, viewModel.PgpSecretKeyHint, StringComparison.Ordinal);
        }

        /// <summary>
        /// Connection is optional to connect but always persisted.
        /// </summary>
        [Fact]
        public void ConnectionIsOptionalToConnectButAlwaysPersisted()
        {
            using var project = new TemporaryProject();
            var settings = CreateSettings();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            viewModel.NodeName = "zz9";
            viewModel.SshPrincipalHint = string.Empty;

            Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
            Assert.NotNull(result!.Configuration.Connection);
            Assert.Equal(string.Empty, result.Configuration.Connection!.PinnedPgpFingerprint);
        }

        /// <summary>
        /// Editor keeps custom variables and validates them.
        /// </summary>
        [Fact]
        public void EditorKeepsCustomVariablesAndValidatesThem()
        {
            using var project = new TemporaryProject();
            var settings = CreateSettings();
            var existing = new NodeConfiguration
            {
                Name = "zz9",
                Variables = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["CUSTOM_FLAG"] = "true"
                }
            };
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing, existing.Identity, connection: null, settings);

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
        /// Legacy connection profile prefills node connection settings.
        /// </summary>
        [Fact]
        public void LegacyConnectionProfilePrefillsNodeConnectionSettings()
        {
            using var session = new FrontendTestSession();
            var existing = session.Service.Snapshot!.Nodes.Values.First();
            var keyPath = Path.Combine(session.ProjectRoot, "id_ed25519");
            var legacy = new Dn42Daemon.Frontend.Services.ConnectionProfileModel
            {
                NodeName = existing.Name,
                BaseUrl = "http://127.0.0.1:8787/",
                UseSshTunnel = true,
                SshHost = "vps.example.com",
                SshUser = "dn42",
                SshPort = 2222,
                RemotePort = 8787,
                AuthenticationMethod = Dn42Daemon.Contracts.Protocol.AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = "0123456789ABCDEF0123456789ABCDEF01234567",
                SshPrincipal = "admin@example",
                SshPrivateKeyPath = keyPath
            };
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(
                existing,
                existing.Identity,
                connection: null,
                session.Settings,
                session.Service.Snapshot,
                legacy);

            Assert.True(viewModel.IsConnectionImported);
            Assert.Equal("vps.example.com", viewModel.SshHost);
            Assert.Equal("2222", viewModel.SshPortText);
            Assert.Equal(keyPath, viewModel.ClientSshPrivateKeyPath);
            Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
            Assert.NotNull(result!.Configuration.Connection);
            Assert.Equal("admin@example", result.Configuration.Connection!.ClientSshPrincipal);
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
            viewModel.Load(existing, existing.Identity, existing.Connection, CreateSettings(), service.Snapshot);
            viewModel.BaseUrl = "http://127.0.0.1:9999/";

            Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
            Assert.Equal(existing.Identity.OwnIpv4, result!.Configuration.Identity.OwnIpv4);
            Assert.Equal(existing.Identity.InternalAsn, result.Configuration.Identity.InternalAsn);
            Assert.Equal(existing.Identity.OwnIpv4, existing.Identity.OwnIpv4);
            Assert.Equal(originalContent, result.IdentityBlockContent);
            Assert.Equal("http://127.0.0.1:9999/", result.Configuration.Connection!.BaseUrl);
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
                    BaseUrl = "http://127.0.0.1:8787/",
                    PinnedPgpFingerprint = "0123456789ABCDEF0123456789ABCDEF01234567"
                }
            });

            var updatedBlock = service.Snapshot!.NodeBlocks["cn1"].Blocks.Single(block =>
                string.Equals(block.Id, "node.id", StringComparison.Ordinal));
            Assert.Equal(originalContent, updatedBlock.Content);
            Assert.NotNull(service.Snapshot.Nodes["cn1"].Connection);
        }

        /// <summary>
        /// Preview builds bird conf from draft node.
        /// </summary>
        [Fact]
        public void PreviewBuildsBirdConfFromDraftNode()
        {
            using var project = new TemporaryProject();
            var service = CreateLoadedService(project);
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(
                existing: null,
                identity: null,
                connection: null,
                CreateSettings(),
                service.Snapshot);
            viewModel.NodeName = "zz9";

            viewModel.RefreshPreviewCommand.Execute(null);

            Assert.Contains("node.id", viewModel.BirdConfPreviewText, StringComparison.Ordinal);
            Assert.Contains("node.id", viewModel.BlocksPreviewText, StringComparison.Ordinal);
            Assert.NotEqual("尚未生成预览", viewModel.PreviewStatus);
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
                connection: null,
                CreateSettings(),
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
            viewModel.Load(existing, existing.Identity, existing.Connection, CreateSettings());
            viewModel.BaseUrl = "http://127.0.0.1:9999/";

            Assert.Equal(sourceBefore, existing.Identity.Source);
            Assert.Equal(ownIpBefore, existing.Identity.OwnIpv4);
            Assert.Equal(baseUrlBefore, existing.Connection?.BaseUrl);
            Assert.Equal(NodeEditorMode.Edit, viewModel.Mode);
        }

        /// <summary>
        /// Ssh authentication skips validation of hidden pgp credentials.
        /// </summary>
        [Fact]
        public void SshAuthenticationSkipsValidationOfHiddenPgpCredentials()
        {
            using var project = new TemporaryProject();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, CreateSettings());
            viewModel.NodeName = "zz9";
            viewModel.SelectedAuthMethod = AuthMethodOption.Find(AuthenticationMethod.Ssh);
            viewModel.ClientPgpSecretKeyPath = "relative/key.asc";
            viewModel.ClientSshPrincipal = "lezi@dn42";
            viewModel.ClientSshPrivateKeyPath = Path.Combine(project.Root, "keys", "id_ed25519");

            Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
            var connection = result!.Configuration.Connection!;
            Assert.Equal(AuthenticationMethod.Ssh, connection.AuthenticationMethod);

            // The value is kept for a later switch back to PGP without blocking this save.
            Assert.Equal("relative/key.asc", connection.ClientPgpSecretKeyPath);
            Assert.Equal("lezi@dn42", connection.ClientSshPrincipal);

            // The visible SSH fields are still validated.
            viewModel.ClientSshPrivateKeyPath = "relative/id_ed25519";
            Assert.False(viewModel.TryBuild(out _, out var pathErrors));
            Assert.Contains(pathErrors, error => error.Contains("节点 SSH 私钥路径", StringComparison.Ordinal));
        }

        /// <summary>
        /// Pgp authentication skips validation of hidden ssh credentials.
        /// </summary>
        [Fact]
        public void PgpAuthenticationSkipsValidationOfHiddenSshCredentials()
        {
            using var project = new TemporaryProject();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, CreateSettings());
            viewModel.NodeName = "zz9";
            viewModel.SelectedAuthMethod = AuthMethodOption.Find(AuthenticationMethod.OpenPgp);
            viewModel.ClientSshPrincipal = "not a principal!";
            viewModel.ClientSshPrivateKeyPath = "relative/id_ed25519";
            viewModel.ClientPgpSecretKeyPath = Path.Combine(project.Root, "keys", "node.asc");

            Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
            var connection = result!.Configuration.Connection!;
            Assert.Equal(AuthenticationMethod.OpenPgp, connection.AuthenticationMethod);
            Assert.Equal("not a principal!", connection.ClientSshPrincipal);

            // PGP credentials are the visible ones here and are still validated.
            viewModel.ClientPgpSecretKeyPath = "relative/key.asc";
            Assert.False(viewModel.TryBuild(out _, out var pathErrors));
            Assert.Contains(pathErrors, error => error.Contains("节点 PGP 私钥路径", StringComparison.Ordinal));
        }

        /// <summary>
        /// Connection mode selects http or ssh tunnel.
        /// </summary>
        [Fact]
        public void ConnectionModeSelectsHttpOrSshTunnel()
        {
            using var project = new TemporaryProject();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, CreateSettings());
            viewModel.NodeName = "zz9";

            Assert.False(viewModel.UseSshTunnel);
            Assert.Equal("HTTP 直连", viewModel.SelectedConnectionMode.Name);

            viewModel.SelectedConnectionMode = ConnectionModeOption.Find(useSshTunnel: true);
            Assert.True(viewModel.UseSshTunnel);
            viewModel.SshHost = "vps.example.com";
            viewModel.SshUser = "dn42";

            Assert.True(viewModel.TryBuild(out var tunnelResult, out var tunnelErrors), string.Join(Environment.NewLine, tunnelErrors));
            var tunnelConnection = tunnelResult!.Configuration.Connection!;
            Assert.True(tunnelConnection.UseSshTunnel);
            Assert.Equal("vps.example.com", tunnelConnection.SshHost);
            Assert.Equal(ConnectionProfileModel.DefaultBaseUrl, tunnelConnection.BaseUrl);

            // Loading a tunnel node selects the matching connection mode.
            var reloaded = new NodeEditorViewModel();
            reloaded.Load(tunnelResult.Configuration, tunnelResult.Configuration.Identity, tunnelConnection, CreateSettings());
            Assert.True(reloaded.UseSshTunnel);
            Assert.Equal("SSH 隧道", reloaded.SelectedConnectionMode.Name);
            Assert.Same(ConnectionModeOption.All[1], reloaded.SelectedConnectionMode);

            // Switching back through the persisted flag keeps the selector in sync.
            viewModel.UseSshTunnel = false;
            Assert.Equal("HTTP 直连", viewModel.SelectedConnectionMode.Name);
            viewModel.BaseUrl = "https://daemon.example.net/";

            Assert.True(viewModel.TryBuild(out var httpResult, out var httpErrors), string.Join(Environment.NewLine, httpErrors));
            Assert.False(httpResult!.Configuration.Connection!.UseSshTunnel);
            Assert.Equal("https://daemon.example.net/", httpResult.Configuration.Connection!.BaseUrl);
        }

        /// <summary>
        /// Creates settings.
        /// </summary>
        /// <param name="pgpSecretKeyPath">The pgp secret key path.</param>
        /// <returns>The computed result.</returns>
        private static AppSettings CreateSettings(string? pgpSecretKeyPath = null)
        {
            return new AppSettings
            {
                ProjectRoot = Path.GetTempPath(),
                RefsRoot = TestPaths.RefsRoot,
                DefaultPgpSecretKeyPath = pgpSecretKeyPath ?? string.Empty,
                DefaultSshPrivateKeyPath = string.Empty,
                DefaultSshPrincipal = string.Empty,
                DefaultAuthenticationMethod = AuthenticationMethod.OpenPgp
            };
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
}
