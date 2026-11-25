using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class SecretVaultTests
    {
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

        [Fact]
        public void FingerprintMatchesDaemonDescriptorHash()
        {
            const string value = "c2VjcmV0LXZhbHVl";

            Assert.Equal(ContentHash.Sha256Hex(value), SecretVault.ComputeFingerprint(value));
            Assert.Equal(ContentHash.Sha256Hex(value), SecretVault.ComputeFingerprint("  " + value + Environment.NewLine));
        }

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

        private sealed class TempDirectory : IDisposable
        {
            public TempDirectory()
            {
                Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(Path);
            }

            public string Path { get; }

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
