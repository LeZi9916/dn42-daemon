using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for secret vault.
    /// </summary>
    public sealed class SecretVaultTests
    {
        /// <summary>
        /// Set get list and remove round trip.
        /// </summary>
        [Fact]
        public void SetGetListAndRemoveRoundTrip()
        {
            using var directory = new TempDirectory();
            var vault = new SecretVault(directory.Path);

            Assert.False(vault.TryGet("cn1", "wg0-key", out _));
            vault.SetValue("cn1", "wg0-key", "  c2VjcmV0  ");

            Assert.True(vault.TryGet("cn1", "wg0-key", out var value));
            Assert.Equal("c2VjcmV0", value);
            Assert.Contains("wg0-key", vault.ListIds("cn1"));

            Assert.True(vault.Remove("cn1", "wg0-key"));
            Assert.False(vault.TryGet("cn1", "wg0-key", out _));
            Assert.False(vault.Remove("cn1", "wg0-key"));
        }

        /// <summary>
        /// Rejects invalid node or secret identifiers.
        /// </summary>
        [Fact]
        public void RejectsInvalidNodeOrSecretIdentifiers()
        {
            using var directory = new TempDirectory();
            var vault = new SecretVault(directory.Path);

            Assert.Throws<ArgumentException>(() => vault.SetValue("../escape", "wg0-key", "value"));
            Assert.Throws<ArgumentException>(() => vault.SetValue("cn1", "../escape", "value"));
            Assert.Throws<ArgumentException>(() => vault.SetValue("cn1", "wg0-key", "   "));
            Assert.False(vault.TryGet("cn1", "../escape", out _));
            Assert.Empty(vault.ListIds("../escape"));
        }

        /// <summary>
        /// Remove node deletes every secret.
        /// </summary>
        [Fact]
        public void RemoveNodeDeletesEverySecret()
        {
            using var directory = new TempDirectory();
            var vault = new SecretVault(directory.Path);
            vault.SetValue("cn1", "wg0-key", "a");
            vault.SetValue("cn1", "wg0-psk", "b");
            vault.SetValue("cn2", "wg0-key", "c");

            vault.RemoveNode("cn1");

            Assert.Empty(vault.ListIds("cn1"));
            Assert.Single(vault.ListIds("cn2"));
        }

        /// <summary>
        /// Fingerprint matches daemon descriptor hash.
        /// </summary>
        [Fact]
        public void FingerprintMatchesDaemonDescriptorHash()
        {
            const string value = "c2VjcmV0LXZhbHVl";

            Assert.Equal(ContentHash.Sha256Hex(value), SecretVault.ComputeFingerprint(value));
            Assert.Equal(ContentHash.Sha256Hex(value), SecretVault.ComputeFingerprint("  " + value + Environment.NewLine));
        }

        /// <summary>
        /// Values are owner only on unix.
        /// </summary>
        [Fact]
        public void ValuesAreOwnerOnlyOnUnix()
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            using var directory = new TempDirectory();
            var vault = new SecretVault(directory.Path);
            vault.SetValue("cn1", "wg0-key", "c2VjcmV0");

            var mode = File.GetUnixFileMode(vault.GetPath("cn1", "wg0-key"));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, mode);
        }

        /// <summary>
        /// Provides the temp directory implementation used by tests.
        /// </summary>
        private sealed class TempDirectory : IDisposable
        {
            /// <summary>
            /// Initializes a new instance of the TempDirectory class.
            /// </summary>
            public TempDirectory()
            {
                Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path);
            }

            /// <summary>
            /// Gets the path.
            /// </summary>
            public string Path { get; }

            /// <summary>
            /// Releases the resources used by the object.
            /// </summary>
            public void Dispose()
            {
                try
                {
                    Directory.Delete(Path, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
    }
}
