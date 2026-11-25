using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for client identity factory.
    /// </summary>
    public sealed class ClientIdentityFactoryTests
    {
        /// <summary>
        /// Creates ssh identity from existing private key.
        /// </summary>
        [Fact]
        public void CreatesSshIdentityFromExistingPrivateKey()
        {
            using var project = new TemporaryProject();
            var keyPath = Path.Combine(project.Root, "id_ed25519");
            File.WriteAllText(keyPath, "dummy private key");
            var profile = new ConnectionProfileModel
            {
                NodeName = "cn1",
                AuthenticationMethod = AuthenticationMethod.Ssh,
                SshPrincipal = "lezi@dn42",
                SshPrivateKeyPath = keyPath
            };

            var created = ClientIdentityFactory.TryCreate(profile, passphrase: null, out var identity, out var error);

            Assert.True(created);
            Assert.Null(error);
            Assert.NotNull(identity);
            Assert.Equal("ssh:lezi@dn42", identity!.Identity);
            Assert.Equal(AuthenticationMethod.Ssh, identity.Method);
        }

        /// <summary>
        /// Missing ssh private key is reported without throwing.
        /// </summary>
        [Fact]
        public void MissingSshPrivateKeyIsReportedWithoutThrowing()
        {
            var profile = new ConnectionProfileModel
            {
                NodeName = "cn1",
                AuthenticationMethod = AuthenticationMethod.Ssh,
                SshPrincipal = "lezi@dn42",
                SshPrivateKeyPath = Path.Combine(Path.GetTempPath(), "dn42-missing-" + Guid.NewGuid().ToString("N"))
            };

            var created = ClientIdentityFactory.TryCreate(profile, passphrase: null, out var identity, out var error);

            Assert.False(created);
            Assert.Null(identity);
            Assert.Contains("SSH 私钥文件不存在", error!, StringComparison.Ordinal);
        }

        /// <summary>
        /// Pgp identity reads the configured secret key file.
        /// </summary>
        [Fact]
        public void PgpIdentityReadsTheConfiguredSecretKeyFile()
        {
            using var project = new TemporaryProject();
            var keyPath = Path.Combine(project.Root, "admin.asc");
            File.WriteAllText(keyPath, "not an armored PGP key");
            var profile = new ConnectionProfileModel
            {
                NodeName = "cn1",
                AuthenticationMethod = AuthenticationMethod.OpenPgp,
                AdminSecretKeyPath = keyPath
            };

            var created = ClientIdentityFactory.TryCreate(profile, passphrase: string.Empty, out var identity, out var error);

            Assert.False(created);
            Assert.Null(identity);
            Assert.False(string.IsNullOrWhiteSpace(error));
        }

        /// <summary>
        /// Missing pgp key path is reported without throwing.
        /// </summary>
        [Fact]
        public void MissingPgpKeyPathIsReportedWithoutThrowing()
        {
            var profile = new ConnectionProfileModel
            {
                NodeName = "cn1",
                AuthenticationMethod = AuthenticationMethod.OpenPgp,
                AdminSecretKeyPath = string.Empty
            };

            var created = ClientIdentityFactory.TryCreate(profile, passphrase: null, out var identity, out var error);

            Assert.False(created);
            Assert.Null(identity);
            Assert.Contains("PGP 私钥文件路径", error!, StringComparison.Ordinal);
        }
    }
}
