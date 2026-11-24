using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class NodeEditorTests
    {
        [Fact]
        public void CreateModeBuildsConfigurationAndIdentityBlock()
        {
            using var project = new TemporaryProject();
            var settings = CreateSettings();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            FillValidCreate(viewModel);

            var built = viewModel.TryBuild(out var result, out var errors);

            Assert.True(built, string.Join(Environment.NewLine, errors));
            Assert.NotNull(result);
            Assert.Equal(NodeEditorMode.Create, result!.Mode);
            Assert.Equal(string.Empty, result.OriginalName);
            Assert.Equal("zz9", result.Configuration.Name);
            Assert.Equal(IdentitySource.Form, result.Configuration.Identity.Source);
            Assert.Equal(4233770123u, result.Configuration.Identity.InternalAsn);
            Assert.Equal(12, result.Configuration.Identity.NodeId);
            Assert.Equal("OWNIP", result.Configuration.Identity.RouterId);
            Assert.Null(result.Configuration.Connection);
            Assert.NotNull(result.IdentityBlockContent);
            Assert.False(string.IsNullOrWhiteSpace(result.IdentityBlockContent));
            Assert.False(viewModel.HasErrors);
        }

        [Fact]
        public void ValidationRejectsInvalidNameAndDuplicateName()
        {
            using var project = new TemporaryProject();
            var settings = CreateSettings();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            FillValidCreate(viewModel);
            viewModel.NodeName = "CN1";

            Assert.False(viewModel.TryBuild(out _, out var nameErrors));
            Assert.Contains(nameErrors, error => error.Contains("节点名称", StringComparison.Ordinal));
            Assert.True(viewModel.HasErrors);

            viewModel.NodeName = "cn1";
            viewModel.IsNodeNameTaken = name => string.Equals(name, "cn1", StringComparison.Ordinal);

            Assert.False(viewModel.TryBuild(out _, out var duplicateErrors));
            Assert.Contains(duplicateErrors, error => error.Contains("已存在", StringComparison.Ordinal));
        }

        [Fact]
        public void ConnectionValidationChecksUrlPortsFingerprintAndKeyPaths()
        {
            using var project = new TemporaryProject();
            var settings = CreateSettings();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            FillValidCreate(viewModel);
            viewModel.HasConnection = true;
            viewModel.BaseUrl = "ftp://example.com";
            viewModel.SshPortText = "70000";
            viewModel.RemotePortText = "0";
            viewModel.PinnedPgpFingerprint = "xyz";
            viewModel.ClientPgpSecretKeyPath = "relative/key.asc";
            viewModel.PinnedPgpPublicKeyArmored = "not a PGP key";

            Assert.False(viewModel.TryBuild(out _, out var errors));
            Assert.Contains(errors, error => error.Contains("节点地址", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("SSH 端口", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("远程 daemon 端口", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("PGP 指纹", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("PGP 公钥", StringComparison.Ordinal));
            Assert.Contains(errors, error => error.Contains("绝对路径", StringComparison.Ordinal));
        }

        [Fact]
        public void FingerprintIsNormalizedAndBlankClientKeysInheritSettings()
        {
            using var project = new TemporaryProject();
            var defaultKeyPath = Path.Combine(project.Root, "keys", "node.asc");
            var settings = CreateSettings(defaultKeyPath);
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            FillValidCreate(viewModel);
            FillValidConnection(viewModel);
            viewModel.PinnedPgpFingerprint = "01:23:45:67:89:ab:cd:ef:01:23:45:67:89:ab:cd:ef:01:23:45:67";

            Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
            Assert.NotNull(result!.Configuration.Connection);
            Assert.Equal(
                "0123456789ABCDEF0123456789ABCDEF01234567",
                result.Configuration.Connection!.PinnedPgpFingerprint);
            Assert.Equal(string.Empty, result.Configuration.Connection.ClientPgpSecretKeyPath);
            Assert.Contains(defaultKeyPath, viewModel.PgpSecretKeyHint, StringComparison.Ordinal);
        }

        [Fact]
        public void VariablesExposeReadOnlyBuiltInsAndValidateCustomRows()
        {
            using var project = new TemporaryProject();
            var settings = CreateSettings();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing: null, identity: null, connection: null, settings);
            FillValidCreate(viewModel);

            var ownIpRow = viewModel.Variables.Single(row => string.Equals(row.Name, "OWNIP", StringComparison.Ordinal));
            Assert.True(ownIpRow.IsBuiltIn);
            Assert.False(ownIpRow.IsEditable);
            Assert.Equal("172.22.137.209", ownIpRow.Value);

            viewModel.OwnIpv4 = "172.22.137.210";
            Assert.Equal("172.22.137.210", ownIpRow.Value);

            viewModel.AddVariableCommand.Execute(null);
            var custom = viewModel.Variables.Last();
            Assert.False(custom.IsBuiltIn);
            Assert.True(custom.IsEditable);
            custom.Name = "CUSTOM_FLAG";
            custom.Value = "true";

            Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
            Assert.Equal("true", result!.Configuration.Variables["CUSTOM_FLAG"]);
            Assert.Equal("true", result.Configuration.Identity.ExtraDefines["CUSTOM_FLAG"]);
            Assert.True(result.Variables.ContainsKey("CUSTOM_FLAG"));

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

            Assert.True(viewModel.HasConnection);
            Assert.True(viewModel.IsConnectionImported);
            Assert.Equal("vps.example.com", viewModel.SshHost);
            Assert.Equal("2222", viewModel.SshPortText);
            Assert.Equal(keyPath, viewModel.ClientSshPrivateKeyPath);
            Assert.True(viewModel.TryBuild(out var result, out var errors), string.Join(Environment.NewLine, errors));
            Assert.NotNull(result!.Configuration.Connection);
            Assert.Equal("admin@example", result.Configuration.Connection!.ClientSshPrincipal);
        }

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

        [Fact]
        public void AddNodeRejectsInvalidOrDuplicateNames()
        {
            using var project = new TemporaryProject();
            var service = CreateLoadedService(project);

            Assert.Throws<ArgumentException>(() => service.AddNode(new NodeConfiguration { Name = "INVALID" }));
            Assert.Throws<InvalidOperationException>(() => service.AddNode(new NodeConfiguration { Name = "cn1" }));
        }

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
            FillValidCreate(viewModel);

            viewModel.RefreshPreviewCommand.Execute(null);

            Assert.Contains("node.id", viewModel.BirdConfPreviewText, StringComparison.Ordinal);
            Assert.Contains("node.id", viewModel.BlocksPreviewText, StringComparison.Ordinal);
            Assert.NotEqual("尚未生成预览", viewModel.PreviewStatus);
            Assert.False(viewModel.IsPreviewStale);
        }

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
            FillValidCreate(viewModel);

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

        [Fact]
        public void LoadDoesNotMutateTheSnapshotConfiguration()
        {
            using var project = new TemporaryProject();
            var service = CreateLoadedService(project);
            var existing = service.Snapshot!.Nodes["de1"];
            var sourceBefore = existing.Identity.Source;
            var ownIpBefore = existing.Identity.OwnIpv4;

            var viewModel = new NodeEditorViewModel();
            viewModel.Load(existing, null, null, CreateSettings());
            viewModel.OwnIpv4 = "172.22.137.250";

            Assert.Equal(sourceBefore, existing.Identity.Source);
            Assert.Equal(ownIpBefore, existing.Identity.OwnIpv4);
            Assert.Equal(NodeEditorMode.Edit, viewModel.Mode);
        }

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

        private static ProjectService CreateLoadedService(TemporaryProject project)
        {
            var service = new ProjectService();
            service.Import(TestPaths.RefsRoot, project.Root);
            return service;
        }

        private static void FillValidCreate(NodeEditorViewModel viewModel)
        {
            viewModel.NodeName = "zz9";
            viewModel.OwnIpv4 = "172.22.137.209";
            viewModel.OwnIpv6 = "fdb6:fc6a:e66c:7200::9";
            viewModel.InternalAsn = "4233770123";
            viewModel.NodeId = "12";
            viewModel.Region = "42";
            viewModel.Country = "1124";
            viewModel.MinBandwidth = "25";
        }

        private static void FillValidConnection(NodeEditorViewModel viewModel)
        {
            viewModel.HasConnection = true;
            viewModel.BaseUrl = "http://127.0.0.1:8787/";
            viewModel.SshPortText = "22";
            viewModel.RemotePortText = "8787";
            viewModel.SelectedAuthMethod = AuthMethodOption.Find(AuthenticationMethod.OpenPgp);
            viewModel.PinnedPgpFingerprint = "0123456789ABCDEF0123456789ABCDEF01234567";
        }
    }
}
