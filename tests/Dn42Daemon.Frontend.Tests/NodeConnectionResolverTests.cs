using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Security.Pgp;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for node connection resolver.
    /// </summary>
    public sealed class NodeConnectionResolverTests
    {
        /// <summary>
        /// Defines the Fingerprint value used by tests.
        /// </summary>
        private const string Fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567";
        /// <summary>
        /// Defines the OtherFingerprint value used by tests.
        /// </summary>
        private const string OtherFingerprint = "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF";
        /// <summary>
        /// Stores the s_publicKey value used by tests.
        /// </summary>
        private static readonly Lazy<(string Armored, string Fingerprint)> s_publicKey = new(CreatePublicKeyCore);

        /// <summary>
        /// Node settings override legacy profile and global settings.
        /// </summary>
        [Fact]
        public void NodeSettingsOverrideLegacyProfileAndGlobalSettings()
        {
            using var project = new TemporaryProject();
            var nodeKeyPath = WriteFile(project, "node-ssh-key");
            var legacyKeyPath = WriteFile(project, "legacy-ssh-key");
            var settingsKeyPath = WriteFile(project, "settings-ssh-key");
            var node = CreateNode(new NodeConnectionSettings
            {
                BaseUrl = "http://10.0.0.1:8787/",
                SshHost = "node-host",
                SshUser = "node-user",
                SshPort = 2222,
                RemotePort = 9000,
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = Fingerprint,
                ClientPgpSecretKeyPath = nodeKeyPath,
                ClientSshPrincipal = "node@dn42",
                ClientSshPrivateKeyPath = nodeKeyPath
            });
            var legacy = new ConnectionProfileModel
            {
                NodeName = "legacy-name",
                BaseUrl = "http://10.0.0.2:8787/",
                SshHost = "legacy-host",
                SshUser = "legacy-user",
                SshPort = 2200,
                RemotePort = 9100,
                SshPrincipal = "legacy@dn42",
                SshPrivateKeyPath = legacyKeyPath,
                AuthenticationMethod = AuthenticationMethod.OpenPgp,
                PinnedPgpFingerprint = OtherFingerprint,
                AdminSecretKeyPath = settingsKeyPath
            };
            var settings = new AppSettings
            {
                DefaultAuthenticationMethod = AuthenticationMethod.OpenPgp,
                DefaultPgpSecretKeyPath = settingsKeyPath,
                DefaultSshPrivateKeyPath = settingsKeyPath,
                DefaultSshPrincipal = "settings@dn42"
            };

            var resolution = NodeConnectionResolver.Resolve(node, legacy, settings);

            Assert.Equal("cn1", resolution.Profile.NodeName);
            Assert.Equal("http://10.0.0.1:8787/", resolution.Profile.BaseUrl);
            Assert.Equal("node-host", resolution.Profile.SshHost);
            Assert.Equal("node-user", resolution.Profile.SshUser);
            Assert.Equal(2222, resolution.Profile.SshPort);
            Assert.Equal(9000, resolution.Profile.RemotePort);
            Assert.Equal("node@dn42", resolution.Profile.SshPrincipal);
            Assert.Equal(nodeKeyPath, resolution.Profile.SshPrivateKeyPath);
            Assert.Equal(AuthenticationMethod.Ssh, resolution.Profile.AuthenticationMethod);
            Assert.Equal(Fingerprint, resolution.Profile.PinnedPgpFingerprint);
            Assert.Equal(ConnectionFieldSource.NodeConfiguration, resolution.SourceOf(ConnectionProfileFields.BaseUrl));
            Assert.Equal(ConnectionFieldSource.NodeConfiguration, resolution.SourceOf(ConnectionProfileFields.SshPrincipal));
            Assert.Equal(ConnectionFieldSource.NodeConfiguration, resolution.SourceOf(ConnectionProfileFields.AdminSecretKeyPath));
            Assert.Equal(13, resolution.FieldSources.Count);
            Assert.True(resolution.CanConnect);
            Assert.Empty(resolution.Errors);
        }

        /// <summary>
        /// Legacy profile fills fields when node connection is absent.
        /// </summary>
        [Fact]
        public void LegacyProfileFillsFieldsWhenNodeConnectionIsAbsent()
        {
            using var project = new TemporaryProject();
            var legacyKeyPath = WriteFile(project, "legacy-ssh-key");
            var settingsKeyPath = WriteFile(project, "settings-ssh-key");
            var node = CreateNode(connection: null);
            var legacy = new ConnectionProfileModel
            {
                NodeName = "legacy-name",
                BaseUrl = "http://10.0.0.2:8787/",
                SshHost = "legacy-host",
                SshUser = "legacy-user",
                SshPort = 2200,
                RemotePort = 9100,
                SshPrincipal = "legacy@dn42",
                SshPrivateKeyPath = legacyKeyPath,
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = OtherFingerprint
            };
            var settings = new AppSettings
            {
                DefaultAuthenticationMethod = AuthenticationMethod.OpenPgp,
                DefaultPgpSecretKeyPath = settingsKeyPath,
                DefaultSshPrivateKeyPath = settingsKeyPath,
                DefaultSshPrincipal = "settings@dn42"
            };

            var resolution = NodeConnectionResolver.Resolve(node, legacy, settings);

            Assert.Equal("cn1", resolution.Profile.NodeName);
            Assert.Equal("http://10.0.0.2:8787/", resolution.Profile.BaseUrl);
            Assert.Equal("legacy-host", resolution.Profile.SshHost);
            Assert.Equal(2200, resolution.Profile.SshPort);
            Assert.Equal(9100, resolution.Profile.RemotePort);
            Assert.Equal("legacy@dn42", resolution.Profile.SshPrincipal);
            Assert.Equal(legacyKeyPath, resolution.Profile.SshPrivateKeyPath);
            Assert.Equal(AuthenticationMethod.Ssh, resolution.Profile.AuthenticationMethod);
            Assert.Equal(OtherFingerprint, resolution.Profile.PinnedPgpFingerprint);
            Assert.Equal(ConnectionFieldSource.LegacyProfile, resolution.SourceOf(ConnectionProfileFields.BaseUrl));
            Assert.Equal(ConnectionFieldSource.LegacyProfile, resolution.SourceOf(ConnectionProfileFields.AuthenticationMethod));
            Assert.Equal(ConnectionFieldSource.LegacyProfile, resolution.SourceOf(ConnectionProfileFields.PinnedPgpFingerprint));
            Assert.True(resolution.CanConnect);
        }

        /// <summary>
        /// Blank node pgp key path inherits settings default.
        /// </summary>
        [Fact]
        public void BlankNodePgpKeyPathInheritsSettingsDefault()
        {
            using var project = new TemporaryProject();
            var settingsKeyPath = WriteFile(project, "settings-pgp-key.asc");
            var node = CreateNode(new NodeConnectionSettings
            {
                BaseUrl = "http://127.0.0.1:8787/",
                AuthenticationMethod = AuthenticationMethod.OpenPgp,
                PinnedPgpFingerprint = Fingerprint,
                ClientPgpSecretKeyPath = string.Empty
            });
            var settings = new AppSettings
            {
                DefaultPgpSecretKeyPath = settingsKeyPath
            };

            var resolution = NodeConnectionResolver.Resolve(node, legacyProfile: null, settings);

            Assert.Equal(settingsKeyPath, resolution.Profile.AdminSecretKeyPath);
            Assert.Equal(ConnectionFieldSource.Settings, resolution.SourceOf(ConnectionProfileFields.AdminSecretKeyPath));
            Assert.True(resolution.IsInheritedFromSettings(ConnectionProfileFields.AdminSecretKeyPath));
            Assert.True(resolution.CanConnect);
        }

        /// <summary>
        /// Blank ssh fields inherit settings defaults.
        /// </summary>
        [Fact]
        public void BlankSshFieldsInheritSettingsDefaults()
        {
            using var project = new TemporaryProject();
            var settingsKeyPath = WriteFile(project, "settings-ssh-key");
            var node = CreateNode(new NodeConnectionSettings
            {
                BaseUrl = "http://127.0.0.1:8787/",
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = Fingerprint,
                ClientSshPrincipal = "   ",
                ClientSshPrivateKeyPath = string.Empty
            });
            var settings = new AppSettings
            {
                DefaultSshPrincipal = "  settings@dn42  ",
                DefaultSshPrivateKeyPath = settingsKeyPath
            };

            var resolution = NodeConnectionResolver.Resolve(node, legacyProfile: null, settings);

            Assert.Equal("settings@dn42", resolution.Profile.SshPrincipal);
            Assert.Equal(settingsKeyPath, resolution.Profile.SshPrivateKeyPath);
            Assert.Equal(ConnectionFieldSource.Settings, resolution.SourceOf(ConnectionProfileFields.SshPrincipal));
            Assert.Equal(ConnectionFieldSource.Settings, resolution.SourceOf(ConnectionProfileFields.SshPrivateKeyPath));
            Assert.True(resolution.CanConnect);
        }

        /// <summary>
        /// Missing node connection uses built in defaults and requires per node fingerprint.
        /// </summary>
        [Fact]
        public void MissingNodeConnectionUsesBuiltInDefaultsAndRequiresPerNodeFingerprint()
        {
            var node = CreateNode(connection: null);
            var settings = new AppSettings
            {
                DefaultPgpSecretKeyPath = @"C:\keys\should-not-be-used.asc",
                DefaultSshPrivateKeyPath = @"C:\keys\should-not-be-used"
            };

            var resolution = NodeConnectionResolver.Resolve(node, legacyProfile: null, settings);

            Assert.Equal("cn1", resolution.Profile.NodeName);
            Assert.Equal(ConnectionProfileModel.DefaultBaseUrl, resolution.Profile.BaseUrl);
            Assert.Equal(ConnectionProfileModel.DefaultSshPort, resolution.Profile.SshPort);
            Assert.Equal(ConnectionProfileModel.DefaultRemotePort, resolution.Profile.RemotePort);
            Assert.Equal(AuthenticationMethod.OpenPgp, resolution.Profile.AuthenticationMethod);
            Assert.Equal(string.Empty, resolution.Profile.PinnedPgpFingerprint);
            Assert.Equal(string.Empty, resolution.Profile.PinnedPgpPublicKeyArmored);
            Assert.Equal(ConnectionFieldSource.BuiltIn, resolution.SourceOf(ConnectionProfileFields.BaseUrl));
            Assert.Equal(ConnectionFieldSource.BuiltIn, resolution.SourceOf(ConnectionProfileFields.SshPort));
            Assert.Equal(ConnectionFieldSource.BuiltIn, resolution.SourceOf(ConnectionProfileFields.PinnedPgpFingerprint));
            Assert.Equal(ConnectionFieldSource.Settings, resolution.SourceOf(ConnectionProfileFields.AdminSecretKeyPath));
            Assert.False(resolution.CanConnect);
            Assert.Contains(
                resolution.Errors,
                issue => issue.Field == ConnectionProfileFields.PinnedPgpFingerprint);
            Assert.Contains(
                resolution.Errors,
                issue => issue.Field == ConnectionProfileFields.AdminSecretKeyPath);
            Assert.DoesNotContain(
                resolution.Errors,
                issue => issue.Field == ConnectionProfileFields.PinnedPgpPublicKeyArmored);
        }

        /// <summary>
        /// Node name is always taken from node configuration.
        /// </summary>
        [Fact]
        public void NodeNameIsAlwaysTakenFromNodeConfiguration()
        {
            var node = CreateNode(new NodeConnectionSettings
            {
                BaseUrl = "http://127.0.0.1:8787/",
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = Fingerprint
            }, name: "node-a");
            var legacy = new ConnectionProfileModel
            {
                NodeName = "legacy-name",
                BaseUrl = "http://127.0.0.1:8787/",
                AuthenticationMethod = AuthenticationMethod.Ssh
            };

            var resolution = NodeConnectionResolver.Resolve(node, legacy, new AppSettings());

            Assert.Equal("node-a", resolution.Profile.NodeName);
            Assert.Equal(ConnectionFieldSource.NodeConfiguration, resolution.SourceOf(ConnectionProfileFields.NodeName));
        }

        /// <summary>
        /// Invalid node values report errors and fall back to legacy values.
        /// </summary>
        [Fact]
        public void InvalidNodeValuesReportErrorsAndFallBackToLegacyValues()
        {
            using var project = new TemporaryProject();
            var legacyKeyPath = WriteFile(project, "legacy-ssh-key");
            var node = CreateNode(new NodeConnectionSettings
            {
                BaseUrl = "not-a-url",
                SshHost = "node-host",
                SshUser = "node-user",
                SshPort = 70000,
                RemotePort = 0,
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = Fingerprint
            });
            var legacy = new ConnectionProfileModel
            {
                NodeName = "cn1",
                BaseUrl = "http://10.0.0.2:8787/",
                SshPrincipal = "legacy@dn42",
                SshPrivateKeyPath = legacyKeyPath,
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = Fingerprint
            };

            var resolution = NodeConnectionResolver.Resolve(node, legacy, new AppSettings());

            Assert.Equal("http://10.0.0.2:8787/", resolution.Profile.BaseUrl);
            Assert.Equal(ConnectionProfileModel.DefaultSshPort, resolution.Profile.SshPort);
            Assert.Equal(ConnectionProfileModel.DefaultRemotePort, resolution.Profile.RemotePort);
            Assert.Equal("legacy@dn42", resolution.Profile.SshPrincipal);
            Assert.Equal(legacyKeyPath, resolution.Profile.SshPrivateKeyPath);
            Assert.Contains(resolution.Errors, issue => issue.Field == ConnectionProfileFields.BaseUrl);
            Assert.Contains(resolution.Errors, issue => issue.Field == ConnectionProfileFields.SshPort);
            Assert.Equal(ConnectionFieldSource.LegacyProfile, resolution.SourceOf(ConnectionProfileFields.BaseUrl));
            Assert.False(resolution.CanConnect);
        }

        /// <summary>
        /// Fingerprint is normalized from colons and lowercase.
        /// </summary>
        [Fact]
        public void FingerprintIsNormalizedFromColonsAndLowercase()
        {
            using var project = new TemporaryProject();
            var keyPath = WriteFile(project, "ssh-key");
            var node = CreateNode(new NodeConnectionSettings
            {
                BaseUrl = "http://127.0.0.1:8787/",
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = "0123:4567:89ab:cdef:0123:4567:89ab:cdef:0123:4567",
                ClientSshPrincipal = "lezi@dn42",
                ClientSshPrivateKeyPath = keyPath
            });

            var resolution = NodeConnectionResolver.Resolve(node, null, new AppSettings());

            Assert.Equal(Fingerprint, resolution.Profile.PinnedPgpFingerprint);
            Assert.True(resolution.CanConnect);
        }

        /// <summary>
        /// Invalid fingerprint blocks connect.
        /// </summary>
        [Fact]
        public void InvalidFingerprintBlocksConnect()
        {
            using var project = new TemporaryProject();
            var keyPath = WriteFile(project, "ssh-key");
            var node = CreateNode(new NodeConnectionSettings
            {
                BaseUrl = "http://127.0.0.1:8787/",
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = "NOT-A-FINGERPRINT",
                ClientSshPrincipal = "lezi@dn42",
                ClientSshPrivateKeyPath = keyPath
            });

            var resolution = NodeConnectionResolver.Resolve(node, null, new AppSettings());

            Assert.False(resolution.CanConnect);
            Assert.Contains(resolution.Errors, issue => issue.Field == ConnectionProfileFields.PinnedPgpFingerprint);
        }

        /// <summary>
        /// Pinned public key must match fingerprint and contain encryption subkey.
        /// </summary>
        [Fact]
        public void PinnedPublicKeyMustMatchFingerprintAndContainEncryptionSubkey()
        {
            using var project = new TemporaryProject();
            var keyPath = WriteFile(project, "ssh-key");
            var publicKey = CreatePublicKey();
            var node = CreateNode(new NodeConnectionSettings
            {
                BaseUrl = "http://127.0.0.1:8787/",
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = Fingerprint,
                PinnedPgpPublicKeyArmored = publicKey.Armored,
                ClientSshPrincipal = "lezi@dn42",
                ClientSshPrivateKeyPath = keyPath
            });

            var resolution = NodeConnectionResolver.Resolve(node, null, new AppSettings());

            Assert.False(resolution.CanConnect);
            Assert.Contains(resolution.Errors, issue => issue.Field == ConnectionProfileFields.PinnedPgpFingerprint);
            Assert.Contains("不一致", resolution.Errors.First(issue => issue.Field == ConnectionProfileFields.PinnedPgpFingerprint).Message, StringComparison.Ordinal);
            Assert.DoesNotContain(resolution.Errors, issue => issue.Field == ConnectionProfileFields.PinnedPgpPublicKeyArmored);
        }

        /// <summary>
        /// Invalid pinned public key is reported.
        /// </summary>
        [Fact]
        public void InvalidPinnedPublicKeyIsReported()
        {
            using var project = new TemporaryProject();
            var keyPath = WriteFile(project, "ssh-key");
            var node = CreateNode(new NodeConnectionSettings
            {
                BaseUrl = "http://127.0.0.1:8787/",
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = Fingerprint,
                PinnedPgpPublicKeyArmored = "not a PGP public key",
                ClientSshPrincipal = "lezi@dn42",
                ClientSshPrivateKeyPath = keyPath
            });

            var resolution = NodeConnectionResolver.Resolve(node, null, new AppSettings());

            Assert.False(resolution.CanConnect);
            Assert.Contains(resolution.Errors, issue => issue.Field == ConnectionProfileFields.PinnedPgpPublicKeyArmored);
        }

        /// <summary>
        /// Matching pinned public key is accepted.
        /// </summary>
        [Fact]
        public void MatchingPinnedPublicKeyIsAccepted()
        {
            using var project = new TemporaryProject();
            var keyPath = WriteFile(project, "ssh-key");
            var publicKey = CreatePublicKey();
            var node = CreateNode(new NodeConnectionSettings
            {
                BaseUrl = "http://127.0.0.1:8787/",
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = publicKey.Fingerprint,
                PinnedPgpPublicKeyArmored = publicKey.Armored,
                ClientSshPrincipal = "lezi@dn42",
                ClientSshPrivateKeyPath = keyPath
            });

            var resolution = NodeConnectionResolver.Resolve(node, null, new AppSettings());

            Assert.True(resolution.CanConnect);
            Assert.Empty(resolution.Errors);
            Assert.Equal(publicKey.Fingerprint, resolution.Profile.PinnedPgpFingerprint);
        }

        /// <summary>
        /// Expands tilde and environment variables.
        /// </summary>
        [Fact]
        public void ExpandsTildeAndEnvironmentVariables()
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Assert.False(string.IsNullOrWhiteSpace(home));
            Assert.Equal(
                Path.Combine(home, "keys", "id_ed25519"),
                NodeConnectionResolver.ExpandPath("~/keys/id_ed25519"));

            var variableName = "DN42_RESOLVER_TEST_" + Guid.NewGuid().ToString("N");
            var expandedRoot = Path.Combine(Path.GetTempPath(), "dn42-expanded");
            try
            {
                Environment.SetEnvironmentVariable(variableName, expandedRoot);
                Assert.Equal(
                    Path.Combine(expandedRoot, "secret.asc"),
                    NodeConnectionResolver.ExpandPath("%" + variableName + "%/secret.asc"));
                Assert.Equal(
                    Path.Combine(expandedRoot, "secret.asc"),
                    NodeConnectionResolver.ExpandPath("$" + variableName + "/secret.asc"));
                Assert.Equal(
                    Path.Combine(expandedRoot, "secret.asc"),
                    NodeConnectionResolver.ExpandPath("${" + variableName + "}/secret.asc"));
            }
            finally
            {
                Environment.SetEnvironmentVariable(variableName, null);
            }
        }

        /// <summary>
        /// Expanded node key paths are used in the resolved profile.
        /// </summary>
        [Fact]
        public void ExpandedNodeKeyPathsAreUsedInTheResolvedProfile()
        {
            using var project = new TemporaryProject();
            var variableName = "DN42_RESOLVER_KEYS_" + Guid.NewGuid().ToString("N");
            try
            {
                Environment.SetEnvironmentVariable(variableName, project.Root);
                var keyPath = WriteFile(project, "secret.asc");
                var node = CreateNode(new NodeConnectionSettings
                {
                    BaseUrl = "http://127.0.0.1:8787/",
                    AuthenticationMethod = AuthenticationMethod.OpenPgp,
                    PinnedPgpFingerprint = Fingerprint,
                    ClientPgpSecretKeyPath = "$" + variableName + "/secret.asc"
                });

                var resolution = NodeConnectionResolver.Resolve(node, null, new AppSettings());

                Assert.Equal(keyPath, resolution.Profile.AdminSecretKeyPath);
                Assert.True(resolution.CanConnect);
            }
            finally
            {
                Environment.SetEnvironmentVariable(variableName, null);
            }
        }

        /// <summary>
        /// Legacy profile import maps paths and trust material.
        /// </summary>
        [Fact]
        public void LegacyProfileImportMapsPathsAndTrustMaterial()
        {
            var legacy = new ConnectionProfileModel
            {
                NodeName = "cn1",
                BaseUrl = " http://10.0.0.2:8787/ ",
                UseSshTunnel = true,
                SshHost = " legacy-host ",
                SshUser = " legacy-user ",
                SshPort = 2200,
                RemotePort = 9100,
                SshPrincipal = " legacy@dn42 ",
                SshPrivateKeyPath = " C:\\keys\\id ",
                AuthenticationMethod = AuthenticationMethod.Ssh,
                PinnedPgpFingerprint = "0123:4567:89ab:cdef:0123:4567:89ab:cdef:0123:4567",
                PinnedPgpPublicKeyArmored = " -----BEGIN PGP PUBLIC KEY BLOCK----- ",
                AdminSecretKeyPath = " C:\\keys\\admin.asc "
            };

            var imported = NodeConnectionResolver.ImportLegacyProfile(legacy);

            Assert.Equal("http://10.0.0.2:8787/", imported.BaseUrl);
            Assert.True(imported.UseSshTunnel);
            Assert.Equal("legacy-host", imported.SshHost);
            Assert.Equal("legacy-user", imported.SshUser);
            Assert.Equal(2200, imported.SshPort);
            Assert.Equal(9100, imported.RemotePort);
            Assert.Equal("legacy@dn42", imported.ClientSshPrincipal);
            Assert.Equal("C:\\keys\\id", imported.ClientSshPrivateKeyPath);
            Assert.Equal(AuthenticationMethod.Ssh, imported.AuthenticationMethod);
            Assert.Equal(Fingerprint, imported.PinnedPgpFingerprint);
            Assert.Equal("C:\\keys\\admin.asc", imported.ClientPgpSecretKeyPath);
            Assert.True(NodeConnectionResolver.TryImportLegacyProfile(legacy, out var tryImported));
            Assert.NotNull(tryImported);
            Assert.Equal(imported.PinnedPgpFingerprint, tryImported!.PinnedPgpFingerprint);
            Assert.False(NodeConnectionResolver.TryImportLegacyProfile(null, out var missing));
            Assert.Null(missing);
        }

        /// <summary>
        /// Creates node.
        /// </summary>
        /// <param name="connection">The connection.</param>
        /// <param name="name">The name.</param>
        /// <returns>The computed result.</returns>
        private static NodeConfiguration CreateNode(NodeConnectionSettings? connection, string name = "cn1")
        {
            return new NodeConfiguration
            {
                Name = name,
                Connection = connection
            };
        }

        /// <summary>
        /// Performs write file.
        /// </summary>
        /// <param name="project">The project.</param>
        /// <param name="fileName">The file name.</param>
        /// <returns>The resulting string.</returns>
        private static string WriteFile(TemporaryProject project, string fileName)
        {
            var path = Path.Combine(project.Root, fileName);
            File.WriteAllText(path, "test key placeholder");
            return path;
        }

        /// <summary>
        /// Creates public key.
        /// </summary>
        /// <returns>The computed result.</returns>
        private static (string Armored, string Fingerprint) CreatePublicKey()
        {
            return s_publicKey.Value;
        }

        /// <summary>
        /// Creates public key core.
        /// </summary>
        /// <returns>The computed result.</returns>
        private static (string Armored, string Fingerprint) CreatePublicKeyCore()
        {
            var key = PgpClientKey.Generate("resolver-test@dn42", string.Empty, keySize: 2048);
            return (key.ExportPublicKeyArmored(), key.Fingerprint);
        }
    }
}
