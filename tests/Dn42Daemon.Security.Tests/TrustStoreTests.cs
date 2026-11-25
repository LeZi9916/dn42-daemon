using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Tests.TestSupport;
using Dn42Daemon.Security.Trust;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    /// <summary>
    /// Contains unit tests for trust store.
    /// </summary>
    public sealed class TrustStoreTests
    {
        /// <summary>
        /// Defines the SshFingerprint value used by tests.
        /// </summary>
        private const string SshFingerprint = "SHA256:0123456789ABCDEF0123456789ABCDEF0123456789AB";

        /// <summary>
        /// Load missing document starts empty.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task LoadMissingDocumentStartsEmpty()
        {
            using var directory = new TestDirectory();
            using var store = new TrustStore(directory.Path);

            await store.LoadAsync(CancellationToken.None);

            Assert.Empty(store.Entries);
            Assert.False(string.IsNullOrWhiteSpace(store.Version));
            Assert.Equal(1, store.Revision);
            Assert.False(File.Exists(directory.GetPath("trust.json")));
        }

        /// <summary>
        /// Add open pgp entry writes normalized document.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task AddOpenPgpEntryWritesNormalizedDocument()
        {
            using var directory = new TestDirectory();
            using var store = new TrustStore(directory.Path);
            await store.LoadAsync(CancellationToken.None);
            var initialVersion = store.Version;

            var entry = new TrustEntry
            {
                Name = "Alice",
                Method = AuthenticationMethod.OpenPgp,
                Identity = TestData.ClientIdentity,
                Role = TrustRole.Admin,
                Fingerprint = "0123 4567 89ab cdef 0123 4567 89ab cdef 0123 4567",
                AddedAt = TestData.DefaultNow
            };

            var result = await store.AddAsync(entry, null, CancellationToken.None);

            Assert.True(result.Success, result.Failure.ToString());
            Assert.NotEqual(initialVersion, result.Version);
            Assert.True(store.Revision > 0);
            Assert.True(File.Exists(directory.GetPath("trust.json")));
            Assert.Single(store.Entries);
            Assert.Equal(
                "0123456789ABCDEF0123456789ABCDEF01234567",
                store.Entries[0].Fingerprint);

            var json = await File.ReadAllTextAsync(
                directory.GetPath("trust.json"),
                TestContext.Current.CancellationToken);
            Assert.Contains("\"identity\":\"alice@example.dn42\"", json, StringComparison.Ordinal);
            Assert.DoesNotContain("PRIVATE KEY", json, StringComparison.Ordinal);

            using var reloaded = new TrustStore(directory.Path);
            await reloaded.LoadAsync(CancellationToken.None);

            Assert.Single(reloaded.Entries);
            Assert.Equal(store.Version, reloaded.Version);
            Assert.Equal(store.Entries[0].Fingerprint, reloaded.Entries[0].Fingerprint);
            Assert.True(reloaded.TryFind(TestData.ClientIdentity, AuthenticationMethod.OpenPgp, out var found));
            Assert.Equal(TrustRole.Admin, found!.Role);
        }

        /// <summary>
        /// Duplicate entry is rejected.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DuplicateEntryIsRejected()
        {
            using var directory = new TestDirectory();
            using var store = new TrustStore(directory.Path);
            await store.LoadAsync(CancellationToken.None);
            var entry = CreateOpenPgpEntry();

            var first = await store.AddAsync(entry, null, CancellationToken.None);
            var second = await store.AddAsync(entry, null, CancellationToken.None);

            Assert.True(first.Success);
            Assert.False(second.Success);
            Assert.Equal(TrustFailureReason.DuplicateEntry, second.Failure);
            Assert.Single(store.Entries);
        }

        /// <summary>
        /// Invalid identity or name is rejected.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="identity">The identity.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Theory]
        [InlineData("", TestData.ClientIdentity)]
        [InlineData("Alice", "")]
        [InlineData("Alice", "alice\n@example.dn42")]
        public async Task InvalidIdentityOrNameIsRejected(string name, string identity)
        {
            using var directory = new TestDirectory();
            using var store = new TrustStore(directory.Path);
            await store.LoadAsync(CancellationToken.None);

            var result = await store.AddAsync(
                new TrustEntry
                {
                    Name = name,
                    Method = AuthenticationMethod.OpenPgp,
                    Identity = identity,
                    Role = TrustRole.Admin,
                    Fingerprint = TestData.Fingerprint,
                    AddedAt = TestData.DefaultNow
                },
                null,
                CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(TrustFailureReason.InvalidEntry, result.Failure);
        }

        /// <summary>
        /// Invalid open pgp fingerprint is rejected.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task InvalidOpenPgpFingerprintIsRejected()
        {
            using var directory = new TestDirectory();
            using var store = new TrustStore(directory.Path);
            await store.LoadAsync(CancellationToken.None);

            var result = await store.AddAsync(
                new TrustEntry
                {
                    Name = "Alice",
                    Method = AuthenticationMethod.OpenPgp,
                    Identity = TestData.ClientIdentity,
                    Role = TrustRole.Admin,
                    Fingerprint = "not-a-fingerprint",
                    AddedAt = TestData.DefaultNow
                },
                null,
                CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(TrustFailureReason.InvalidEntry, result.Failure);
        }

        /// <summary>
        /// Set role changes version and entry.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task SetRoleChangesVersionAndEntry()
        {
            using var directory = new TestDirectory();
            using var store = new TrustStore(directory.Path);
            await store.LoadAsync(CancellationToken.None);
            await store.AddAsync(CreateOpenPgpEntry(), null, CancellationToken.None);
            var adminVersion = store.Version;

            var result = await store.SetRoleAsync(
                TestData.ClientIdentity,
                AuthenticationMethod.OpenPgp,
                TrustRole.ReadOnly,
                CancellationToken.None);

            Assert.True(result.Success, result.Failure.ToString());
            Assert.NotEqual(adminVersion, result.Version);
            Assert.Equal(TrustRole.ReadOnly, store.Entries[0].Role);
            Assert.True(store.TryFind(TestData.ClientIdentity, AuthenticationMethod.OpenPgp, out var found));
            Assert.Equal(TrustRole.ReadOnly, found!.Role);
        }

        /// <summary>
        /// Remove deletes entry and ssh key file.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RemoveDeletesEntryAndSshKeyFile()
        {
            using var directory = new TestDirectory();
            using var store = new TrustStore(directory.Path);
            await store.LoadAsync(CancellationToken.None);

            var entry = new TrustEntry
            {
                Name = "Bob",
                Method = AuthenticationMethod.Ssh,
                Identity = "bob@example.dn42",
                Role = TrustRole.ReadOnly,
                Fingerprint = null,
                AddedAt = TestData.DefaultNow
            };

            var added = await store.AddAsync(entry, TestData.SshPublicKey, CancellationToken.None);

            Assert.True(added.Success, added.Failure.ToString());
            Assert.Single(store.Entries);
            Assert.NotNull(store.Entries[0].Fingerprint);
            Assert.True(FingerprintText.TryComputeSshFingerprint(TestData.SshPublicKey, out var computed));
            Assert.Equal(computed, store.Entries[0].Fingerprint);
            Assert.True(store.TryGetSshPublicKey("bob@example.dn42", out var key));
            Assert.Equal(TestData.SshPublicKey, key);
            Assert.Single(Directory.GetFiles(directory.GetPath("ssh")));

            var versionBeforeRemove = store.Version;
            var removed = await store.RemoveAsync("bob@example.dn42", AuthenticationMethod.Ssh, CancellationToken.None);

            Assert.True(removed.Success, removed.Failure.ToString());
            Assert.NotEqual(versionBeforeRemove, removed.Version);
            Assert.Empty(store.Entries);
            Assert.False(store.TryGetSshPublicKey("bob@example.dn42", out _));
            Assert.Empty(Directory.GetFiles(directory.GetPath("ssh")));
        }

        /// <summary>
        /// Ssh entry reloads public key file.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task SshEntryReloadsPublicKeyFile()
        {
            using var directory = new TestDirectory();
            using var store = new TrustStore(directory.Path);
            await store.LoadAsync(CancellationToken.None);

            var added = await store.AddAsync(
                new TrustEntry
                {
                    Name = "Bob",
                    Method = AuthenticationMethod.Ssh,
                    Identity = "bob@example.dn42",
                    Role = TrustRole.ReadOnly,
                    Fingerprint = null,
                    AddedAt = TestData.DefaultNow
                },
                TestData.SshPublicKey,
                CancellationToken.None);

            Assert.True(added.Success, added.Failure.ToString());

            using var reloaded = new TrustStore(directory.Path);
            await reloaded.LoadAsync(CancellationToken.None);

            Assert.Single(reloaded.Entries);
            Assert.Equal(store.Version, reloaded.Version);
            Assert.True(reloaded.TryGetSshPublicKey("bob@example.dn42", out var key));
            Assert.Equal(TestData.SshPublicKey, key);
            Assert.True(FingerprintText.TryComputeSshFingerprint(key, out var fingerprint));
            Assert.Equal(fingerprint, reloaded.Entries[0].Fingerprint);
        }

        /// <summary>
        /// Ssh fingerprint mismatch is rejected.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task SshFingerprintMismatchIsRejected()
        {
            using var directory = new TestDirectory();
            using var store = new TrustStore(directory.Path);
            await store.LoadAsync(CancellationToken.None);

            var result = await store.AddAsync(
                new TrustEntry
                {
                    Name = "Bob",
                    Method = AuthenticationMethod.Ssh,
                    Identity = "bob@example.dn42",
                    Role = TrustRole.ReadOnly,
                    Fingerprint = SshFingerprint,
                    AddedAt = TestData.DefaultNow
                },
                TestData.SshPublicKey,
                CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(TrustFailureReason.FingerprintMismatch, result.Failure);
        }

        /// <summary>
        /// Ssh entry requires public key.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task SshEntryRequiresPublicKey()
        {
            using var directory = new TestDirectory();
            using var store = new TrustStore(directory.Path);
            await store.LoadAsync(CancellationToken.None);

            var result = await store.AddAsync(
                new TrustEntry
                {
                    Name = "Bob",
                    Method = AuthenticationMethod.Ssh,
                    Identity = "bob@example.dn42",
                    Role = TrustRole.ReadOnly,
                    Fingerprint = SshFingerprint,
                    AddedAt = TestData.DefaultNow
                },
                null,
                CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(TrustFailureReason.KeyMissing, result.Failure);
        }

        /// <summary>
        /// Version is stable regardless of insertion order.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task VersionIsStableRegardlessOfInsertionOrder()
        {
            using var firstDirectory = new TestDirectory();
            using var secondDirectory = new TestDirectory();
            using var firstStore = new TrustStore(firstDirectory.Path);
            using var secondStore = new TrustStore(secondDirectory.Path);
            await firstStore.LoadAsync(CancellationToken.None);
            await secondStore.LoadAsync(CancellationToken.None);

            var alice = CreateOpenPgpEntry();
            var bob = new TrustEntry
            {
                Name = "Bob",
                Method = AuthenticationMethod.OpenPgp,
                Identity = "bob@example.dn42",
                Role = TrustRole.ReadOnly,
                Fingerprint = "CDEFCDEFCDEFCDEFCDEFCDEFCDEFCDEFCDEFCDEF",
                AddedAt = TestData.DefaultNow
            };

            await firstStore.AddAsync(alice, null, CancellationToken.None);
            await firstStore.AddAsync(bob, null, CancellationToken.None);

            await secondStore.AddAsync(bob, null, CancellationToken.None);
            await secondStore.AddAsync(alice, null, CancellationToken.None);

            Assert.Equal(firstStore.Version, secondStore.Version);
        }

        /// <summary>
        /// Invalid document is rejected.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task InvalidDocumentIsRejected()
        {
            using var directory = new TestDirectory();
            await File.WriteAllTextAsync(
                directory.GetPath("trust.json"),
                "{ \"unexpected\": true }",
                TestContext.Current.CancellationToken);

            using var store = new TrustStore(directory.Path);

            var exception = await Assert.ThrowsAsync<TrustStoreException>(
                () => store.LoadAsync(CancellationToken.None));

            Assert.Equal(TrustFailureReason.InvalidDocument, exception.Reason);
        }

        /// <summary>
        /// Unsupported schema version is rejected.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task UnsupportedSchemaVersionIsRejected()
        {
            using var directory = new TestDirectory();
            await File.WriteAllTextAsync(
                directory.GetPath("trust.json"),
                "{ \"schemaVersion\": 2, \"entries\": [] }",
                TestContext.Current.CancellationToken);

            using var store = new TrustStore(directory.Path);

            var exception = await Assert.ThrowsAsync<TrustStoreException>(
                () => store.LoadAsync(CancellationToken.None));

            Assert.Equal(TrustFailureReason.InvalidDocument, exception.Reason);
        }

        /// <summary>
        /// Null entries list is rejected.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task NullEntriesListIsRejected()
        {
            using var directory = new TestDirectory();
            await File.WriteAllTextAsync(
                directory.GetPath("trust.json"),
                "{ \"schemaVersion\": 1, \"entries\": null }",
                TestContext.Current.CancellationToken);

            using var store = new TrustStore(directory.Path);

            var exception = await Assert.ThrowsAsync<TrustStoreException>(
                () => store.LoadAsync(CancellationToken.None));

            Assert.Equal(TrustFailureReason.InvalidDocument, exception.Reason);
        }

        /// <summary>
        /// Duplicate document entries are rejected.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DuplicateDocumentEntriesAreRejected()
        {
            using var directory = new TestDirectory();
            var document = new TrustStoreDocument
            {
                SchemaVersion = 1,
                Entries =
                [
                    CreateOpenPgpEntry(),
                    CreateOpenPgpEntry()
                ]
            };

            var json = JsonSerializer.SerializeToUtf8Bytes(document, Dn42JsonContext.Default.TrustStoreDocument);
            await File.WriteAllBytesAsync(
                directory.GetPath("trust.json"),
                json,
                TestContext.Current.CancellationToken);

            using var store = new TrustStore(directory.Path);

            var exception = await Assert.ThrowsAsync<TrustStoreException>(
                () => store.LoadAsync(CancellationToken.None));

            Assert.Equal(TrustFailureReason.InvalidDocument, exception.Reason);
        }

        /// <summary>
        /// Creates open pgp entry.
        /// </summary>
        /// <returns>The computed result.</returns>
        private static TrustEntry CreateOpenPgpEntry()
        {
            return new TrustEntry
            {
                Name = "Alice",
                Method = AuthenticationMethod.OpenPgp,
                Identity = TestData.ClientIdentity,
                Role = TrustRole.Admin,
                Fingerprint = TestData.Fingerprint,
                AddedAt = TestData.DefaultNow
            };
        }
    }
}
