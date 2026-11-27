using Dn42Daemon.Client;
using Renci.SshNet;
using Renci.SshNet.Common;
using System.Globalization;
using System.Security.Cryptography;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Checks the bounded SSH receive path against a disposable real OpenSSH server.</summary>
public sealed class SshReceiveIntegrationTests
{
    /// <summary>Gets whether the Linux SSH integration fixture has supplied its credentials.</summary>
    public static bool HasFixture => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_PUBLIC_PIN"));

    /// <summary>Checks SSH window credit does not grow until the client consumes queued bytes.</summary>
    /// <returns>A task representing the live channel verification.</returns>
    [Fact(Skip = "Requires the disposable OpenSSH fixture.", SkipUnless = nameof(HasFixture))]
    public async Task ReceiveWindowFollowsTheConsumer()
    {
        using var key = new PrivateKeyFile(Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_KEY")!);
        using var ssh = await ConnectAsync(key);
        using var command = ssh.CreateCommand("dn42-test-receive-window");
        command.LimitOutput(1024 * 1024, 32 * 1024, 256 * 1024);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var result = command.ExecuteAsync(deadline.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(350), deadline.Token);
        Assert.False(result.IsCompleted);

        using var output = new MemoryStream();
        await command.OutputStream.CopyToAsync(output, deadline.Token).WaitAsync(deadline.Token);
        await result.WaitAsync(deadline.Token);
        Assert.Equal(1024 * 1024, output.Length);
        Assert.Equal(0, command.ExitStatus);
    }

    /// <summary>Checks that a real command exceeding its stderr byte budget terminates the SSH session.</summary>
    /// <returns>A task representing the live limit verification.</returns>
    [Fact(Skip = "Requires the disposable OpenSSH fixture.", SkipUnless = nameof(HasFixture))]
    public async Task ExcessExtendedOutputFailsTheSshChannel()
    {
        using var key = new PrivateKeyFile(Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_KEY")!);
        using var ssh = await ConnectAsync(key);
        using var command = ssh.CreateCommand("dn42-test-stderr-limit");
        command.LimitOutput(1024 * 1024, 32 * 1024, 256 * 1024);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var failure = await Assert.ThrowsAsync<SshConnectionException>(
            () => command.ExecuteAsync(deadline.Token).WaitAsync(deadline.Token));
        Assert.Contains("output limit", failure.Message, StringComparison.Ordinal);
    }

    /// <summary>Gets whether the test fixture also listens with a legacy-only key exchange offer.</summary>
    public static bool HasLegacyFixture => HasFixture &&
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_LEGACY_PORT"));

    /// <summary>Checks pinned hosts still cannot negotiate legacy key exchange methods.</summary>
    /// <returns>A task representing the rejected negotiation.</returns>
    [Fact(Skip = "Requires the disposable legacy SSH listener.", SkipUnless = nameof(HasLegacyFixture))]
    public async Task LegacyKeyExchangeIsRejected()
    {
        using var key = new PrivateKeyFile(Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_KEY")!);
        var port = int.Parse(Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_LEGACY_PORT")!, CultureInfo.InvariantCulture);

        var failure = await Assert.ThrowsAnyAsync<SshException>(() => ConnectAsync(key, port));
        Assert.Contains("key exchange", failure.Message, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Connects with the real deployment algorithm policy and pinned host key.</summary>
    /// <param name="key">The temporary integration account key.</param>
    /// <param name="listenerPort">An optional alternate loopback listener.</param>
    /// <returns>The authenticated SSH client.</returns>
    /// <exception cref="SshException">OpenSSH rejects the connection.</exception>
    private static async Task<SshClient> ConnectAsync(PrivateKeyFile key, int? listenerPort = null)
    {
        var user = Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_USER")!;
        var port = listenerPort ?? int.Parse(Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_PORT")!, CultureInfo.InvariantCulture);
        var pin = SshApiConnection.ParseFingerprint(Environment.GetEnvironmentVariable("DN42_SSH_SMOKE_PUBLIC_PIN")!);
        using var authentication = new PrivateKeyAuthenticationMethod(user, SshAlgorithmPolicy.RestrictKey(key));
        var settings = new ConnectionInfo("127.0.0.1", port, user, authentication);
        SshAlgorithmPolicy.Apply(settings);
        var client = new SshClient(settings);
        client.HostKeyReceived += (_, args) => args.CanTrust =
            CryptographicOperations.FixedTimeEquals(pin, SHA256.HashData(args.HostKey));

        try
        {
            await client.ConnectAsync(TestContext.Current.CancellationToken);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }
}
