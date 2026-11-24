using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class ConnectionProfileStoreTests
    {
        [Fact]
        public void SaveProfilePersistsOnlyNonSecretMaterial()
        {
            using var project = new TemporaryProject();
            var store = new ConnectionProfileStore(Path.Combine(project.Root, "connections.json"));
            var profile = CreateProfile();

            store.SaveProfile(profile);

            var json = File.ReadAllText(store.StorePath);
            Assert.Contains("\"NodeName\": \"cn1\"", json, StringComparison.Ordinal);
            Assert.Contains("0123456789ABCDEF", json, StringComparison.Ordinal);
            Assert.Contains("admin.asc", json, StringComparison.Ordinal);
            Assert.Contains("-----BEGIN PGP PUBLIC KEY BLOCK-----", json, StringComparison.Ordinal);
            Assert.DoesNotContain("passphrase", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PRIVATE KEY BLOCK", json, StringComparison.Ordinal);
            Assert.DoesNotContain("SecretValues", json, StringComparison.Ordinal);

            using var document = JsonDocument.Parse(json);
            var profiles = document.RootElement.GetProperty("Profiles");
            var profileElement = profiles.EnumerateArray().Single();
            var serializedNames = profileElement.EnumerateObject().Select(static property => property.Name).ToHashSet(StringComparer.Ordinal);
            var modelNames = typeof(ConnectionProfileModel)
                .GetProperties()
                .Select(static property => property.Name)
                .ToHashSet(StringComparer.Ordinal);
            Assert.True(serializedNames.SetEquals(modelNames));
            Assert.DoesNotContain(modelNames, static name => name.Contains("Pass", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(modelNames, static name => name.Contains("Content", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(modelNames, static name => name.Contains("SecretKeyArmored", StringComparison.OrdinalIgnoreCase));

            var loaded = store.Find("cn1");
            Assert.NotNull(loaded);
            Assert.Equal("cn1", loaded!.NodeName);
            Assert.Equal("http://127.0.0.1:8787/", loaded.BaseUrl);
            Assert.True(loaded.UseSshTunnel);
            Assert.Equal("dn42.example.net", loaded.SshHost);
            Assert.Equal("root", loaded.SshUser);
            Assert.Equal(2222, loaded.SshPort);
            Assert.Equal("lezi@dn42", loaded.SshPrincipal);
            Assert.Equal(@"C:\keys\id_ed25519", loaded.SshPrivateKeyPath);
            Assert.Equal(AuthenticationMethod.OpenPgp, loaded.AuthenticationMethod);
            Assert.Equal("0123456789ABCDEF0123456789ABCDEF01234567", loaded.PinnedPgpFingerprint);
            Assert.Contains("BEGIN PGP PUBLIC KEY BLOCK", loaded.PinnedPgpPublicKeyArmored, StringComparison.Ordinal);
            Assert.Equal(@"C:\keys\admin.asc", loaded.AdminSecretKeyPath);
        }

        [Fact]
        public void SaveProfileReplacesExistingProfileWithSameNodeName()
        {
            using var project = new TemporaryProject();
            var store = new ConnectionProfileStore(Path.Combine(project.Root, "connections.json"));
            store.SaveProfile(CreateProfile());
            store.SaveProfile(new ConnectionProfileModel
            {
                NodeName = "cn1",
                BaseUrl = "http://10.0.0.1:9000/",
                PinnedPgpFingerprint = "FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF"
            });

            var document = store.Load();
            var profile = Assert.Single(document.Profiles);
            Assert.Equal("http://10.0.0.1:9000/", profile.BaseUrl);
            Assert.Equal("cn1", document.LastNodeName);
        }

        [Fact]
        public void LoadReturnsEmptyDocumentForMissingOrCorruptFile()
        {
            using var project = new TemporaryProject();
            var store = new ConnectionProfileStore(Path.Combine(project.Root, "connections.json"));

            Assert.Empty(store.Load().Profiles);

            File.WriteAllText(store.StorePath, "{ not json");
            Assert.Empty(store.Load().Profiles);

            Assert.Null(store.Find("cn1"));
        }

        [Fact]
        public void DefaultPathLivesInApplicationData()
        {
            var path = ConnectionProfileStore.GetDefaultPath();

            Assert.EndsWith(Path.Combine("Dn42Daemon", "connections.json"), path, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                path,
                StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void ViewModelProfileExcludesPassphrase()
        {
            using var session = new FrontendTestSession();
            var keyPath = Path.Combine(session.ProjectRoot, "test-ssh-key");
            File.WriteAllText(keyPath, "not a real key; identity creation reads the file only for validation");
            var viewModel = session.ConnectionViewModel;
            viewModel.NodeName = "cn1";
            viewModel.PinnedFingerprint = "0123 4567 89AB CDEF 0123 4567 89AB CDEF 0123 4567";
            viewModel.SelectedAuthMethod = AuthMethodOption.Find(AuthenticationMethod.Ssh);
            viewModel.SshPrincipal = "lezi@dn42";
            viewModel.SshPrivateKeyPath = keyPath;
            viewModel.Passphrase = "do-not-persist-this-passphrase";

            Assert.True(viewModel.TryCreateProfile(out var profile));
            Assert.NotNull(profile);
            Assert.Equal("0123456789ABCDEF0123456789ABCDEF01234567", profile!.PinnedPgpFingerprint);
            Assert.Equal(AuthenticationMethod.Ssh, profile.AuthenticationMethod);
            Assert.Equal(keyPath, profile.SshPrivateKeyPath);

            session.ProfileStore.SaveProfile(profile);
            var json = File.ReadAllText(session.ProfileStore.StorePath);
            Assert.DoesNotContain("do-not-persist-this-passphrase", json, StringComparison.Ordinal);
            Assert.DoesNotContain("passphrase", json, StringComparison.OrdinalIgnoreCase);
        }

        private static ConnectionProfileModel CreateProfile()
        {
            return new ConnectionProfileModel
            {
                NodeName = "cn1",
                BaseUrl = "http://127.0.0.1:8787/",
                UseSshTunnel = true,
                SshHost = "dn42.example.net",
                SshUser = "root",
                SshPort = 2222,
                RemotePort = 8787,
                SshPrincipal = "lezi@dn42",
                SshPrivateKeyPath = @"C:\keys\id_ed25519",
                AuthenticationMethod = AuthenticationMethod.OpenPgp,
                PinnedPgpFingerprint = "0123456789ABCDEF0123456789ABCDEF01234567",
                PinnedPgpPublicKeyArmored = "-----BEGIN PGP PUBLIC KEY BLOCK-----\n\nZmFrZQ==\n-----END PGP PUBLIC KEY BLOCK-----",
                AdminSecretKeyPath = @"C:\keys\admin.asc"
            };
        }
    }
}
