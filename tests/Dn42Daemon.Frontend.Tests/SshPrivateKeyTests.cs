using Dn42Daemon.Client;
using System.Security.Cryptography;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Tests the error codes surfaced by the real SSH.NET private key parser.</summary>
public sealed class SshPrivateKeyTests
{
    /// <summary>Checks that missing and incorrect PKCS#8 passphrases are distinct.</summary>
    [Fact]
    public void RequiresPassphraseOnlyForAnEncryptedPrivateKey()
    {
        using var temp = new TemporaryProject();
        var keyFile = Path.Combine(temp.Root, "test-key");
        using var rsa = RSA.Create(2048);
        File.WriteAllText(keyFile, rsa.ExportEncryptedPkcs8PrivateKeyPem(
            "test-passphrase", new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 2048)));

        var required = Assert.Throws<DaemonClientException>(() => SshApiConnection.LoadPrivateKey(keyFile, null));
        Assert.Equal("ssh_key_passphrase_required", required.Code);
        var wrong = Assert.Throws<DaemonClientException>(() => SshApiConnection.LoadPrivateKey(keyFile, "wrong"));
        Assert.Equal("ssh_key_unavailable", wrong.Code);
        using (var opened = SshApiConnection.LoadPrivateKey(keyFile, "test-passphrase"))
        {
            Assert.NotEmpty(opened.HostKeyAlgorithms);
        }

        File.WriteAllText(keyFile, rsa.ExportPkcs8PrivateKeyPem());
        using var unencrypted = SshApiConnection.LoadPrivateKey(keyFile, null);
        Assert.NotEmpty(unencrypted.HostKeyAlgorithms);

        File.WriteAllText(keyFile, "-----BEGIN ENCRYPTED PRIVATE KEY-----\nZm9v\n-----END ENCRYPTED PRIVATE KEY-----");
        Assert.Equal("ssh_key_unavailable",
            Assert.Throws<DaemonClientException>(() => SshApiConnection.LoadPrivateKey(keyFile, null)).Code);
        File.Delete(keyFile);
        Assert.Equal("ssh_key_unavailable",
            Assert.Throws<DaemonClientException>(() => SshApiConnection.LoadPrivateKey(keyFile, null)).Code);
    }

    /// <summary>Checks the real OpenSSH key-container flow when a disposable fixture is available.</summary>
    /// <returns>The encrypted SSH connection verification task.</returns>
    [Fact(Skip = "Requires a disposable OpenSSH listener and encrypted test key.", SkipUnless = nameof(HasEncryptedFixture))]
    public async Task ConnectsToOpenSshUsingEncryptedPrivateKey()
    {
        var profile = new ClientConnectionProfile
        {
            NodeName = "demo",
            SshHost = "127.0.0.1",
            SshPort = int.Parse(Environment.GetEnvironmentVariable("DN42_ENCRYPTED_TEST_PORT")!,
                System.Globalization.CultureInfo.InvariantCulture),
            SshUser = Environment.GetEnvironmentVariable("DN42_ENCRYPTED_TEST_USER")!,
            SshHostKeyFingerprint = Environment.GetEnvironmentVariable("DN42_ENCRYPTED_TEST_HOST_PIN")!,
            SshIdentityFile = Environment.GetEnvironmentVariable("DN42_ENCRYPTED_TEST_KEY")
        };
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var client = new DaemonClient();
        var required = await Assert.ThrowsAsync<DaemonClientException>(() => client.ConnectAsync(profile, null, cancellationToken));
        Assert.Equal("ssh_key_passphrase_required", required.Code);
        var wrong = await Assert.ThrowsAsync<DaemonClientException>(() => client.ConnectAsync(profile, "wrong", cancellationToken));
        Assert.Equal("ssh_key_unavailable", wrong.Code);
        var connected = await client.ConnectAsync(profile, "test-passphrase", cancellationToken);
        Assert.Equal("demo", connected.NodeName);
        Assert.True(client.IsConnected);
    }

    /// <summary>Gets whether the disposable encrypted-key fixture was provided.</summary>
    public static bool HasEncryptedFixture => Environment.GetEnvironmentVariable("DN42_ENCRYPTED_TEST_KEY") is not null;
}
