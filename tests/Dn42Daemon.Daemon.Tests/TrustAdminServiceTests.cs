using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Daemon.Admin;
using Dn42Daemon.Security.Trust;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    /// <summary>
    /// Contains unit tests for trust admin service.
    /// </summary>
    public sealed class TrustAdminServiceTests
    {
        /// <summary>
        /// Add imports pgp key and remove deletes the entry.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task AddImportsPgpKeyAndRemoveDeletesTheEntry()
        {
            var root = CreateTempDirectory();
            try
            {
                using var trust = new TrustStore(Path.Combine(root, "trusted"));
                await trust.LoadAsync(TestContext.Current.CancellationToken);
                var service = new TrustAdminService(
                    trust,
                    static (_, _) => Task.FromResult("0123456789ABCDEF0123456789ABCDEF01234567"));

                var add = await service.AddAsync(
                    new TrustAddRequest
                    {
                        Method = "pgp",
                        Name = "dev",
                        Role = "admin",
                        PublicKeyArmored = "-----BEGIN PGP PUBLIC KEY BLOCK-----"
                    },
                    TestContext.Current.CancellationToken);

                Assert.True(add.Success, add.Failure);
                Assert.Equal("pgp:0123456789ABCDEF0123456789ABCDEF01234567", add.Entry?.Identity);
                Assert.Equal(TrustRole.Admin, add.Entry?.Role);
                Assert.Single(service.List());

                var remove = await service.RemoveAsync(
                    new TrustRemoveRequest { Identity = add.Entry!.Identity, Method = "pgp" },
                    TestContext.Current.CancellationToken);

                Assert.True(remove.Success, remove.Failure);
                Assert.Empty(service.List());
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>
        /// Add rejects invalid requests.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task AddRejectsInvalidRequests()
        {
            var root = CreateTempDirectory();
            try
            {
                using var trust = new TrustStore(Path.Combine(root, "trusted"));
                await trust.LoadAsync(TestContext.Current.CancellationToken);
                var service = new TrustAdminService(trust, (_, _) => throw new InvalidOperationException("not used"));

                var noName = await service.AddAsync(
                    new TrustAddRequest { Method = "pgp", Name = " ", Role = "admin" },
                    TestContext.Current.CancellationToken);
                Assert.False(noName.Success);
                Assert.Equal("name_required", noName.Failure);

                var badMethod = await service.AddAsync(
                    new TrustAddRequest { Method = "kerberos", Name = "dev", Role = "admin" },
                    TestContext.Current.CancellationToken);
                Assert.False(badMethod.Success);
                Assert.Equal("invalid_method", badMethod.Failure);

                var missingPrincipal = await service.AddAsync(
                    new TrustAddRequest
                    {
                        Method = "ssh",
                        Name = "dev",
                        Role = "readOnly",
                        SshPublicKey = "ssh-ed25519 AAAAC3Nza"
                    },
                    TestContext.Current.CancellationToken);
                Assert.False(missingPrincipal.Success);
                Assert.Equal("principal_required", missingPrincipal.Failure);

                var missingKey = await service.AddAsync(
                    new TrustAddRequest { Method = "pgp", Name = "dev", Role = "admin" },
                    TestContext.Current.CancellationToken);
                Assert.False(missingKey.Success);
                Assert.Equal("public_key_required", missingKey.Failure);

                var removeUnknown = await service.RemoveAsync(
                    new TrustRemoveRequest { Identity = "pgp:DEADBEEF", Method = "pgp" },
                    TestContext.Current.CancellationToken);
                Assert.False(removeUnknown.Success);

                var badRemoveMethod = await service.RemoveAsync(
                    new TrustRemoveRequest { Identity = "pgp:DEADBEEF", Method = "token" },
                    TestContext.Current.CancellationToken);
                Assert.False(badRemoveMethod.Success);
                Assert.Equal("invalid_method", badRemoveMethod.Failure);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>
        /// Add seeds ssh entry with computed fingerprint.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task AddSeedsSshEntryWithComputedFingerprint()
        {
            var root = CreateTempDirectory();
            try
            {
                using var trust = new TrustStore(Path.Combine(root, "trusted"));
                await trust.LoadAsync(TestContext.Current.CancellationToken);
                var service = new TrustAdminService(trust, null);

                var add = await service.AddAsync(
                    new TrustAddRequest
                    {
                        Method = "ssh",
                        Name = "dev",
                        Role = "readOnly",
                        Principal = "dev@dn42",
                        SshPublicKey = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIFakeKeyForTests dev@dn42"
                    },
                    TestContext.Current.CancellationToken);

                Assert.True(add.Success, add.Failure);
                var entry = Assert.Single(service.List());
                Assert.Equal("ssh:dev@dn42", entry.Identity);
                Assert.Equal(TrustRole.ReadOnly, entry.Role);
                Assert.False(string.IsNullOrWhiteSpace(add.Entry?.Fingerprint));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>
        /// Creates temp directory.
        /// </summary>
        /// <returns>The resulting string.</returns>
        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
