using Dn42Daemon.Contracts.Protocol;
using Renci.SshNet;
using Renci.SshNet.Common;
using SshNet.Agent;
using System.Security.Cryptography;

namespace Dn42Daemon.Client;

/// <summary>Represents an authenticated SSH transport that can open a private API channel.</summary>
internal interface ISshApiConnection : IDisposable
{
    /// <summary>Gets whether the underlying SSH connection is available.</summary>
    bool IsConnected { get; }

    /// <summary>Opens the fixed remote API command and transfers ownership of the channel stream.</summary>
    /// <param name="cancellationToken">The token that cancels opening the channel.</param>
    /// <returns>The private duplex stream for one HTTP request.</returns>
    ValueTask<Stream> OpenStreamAsync(CancellationToken cancellationToken);
}

/// <summary>Creates SSH.NET connections to the fixed server-side API bridge.</summary>
internal sealed class SshApiConnection : ISshApiConnection
{
    /// <summary>The maximum number of active management channels on one authenticated connection.</summary>
    private const int MaxManagementChannels = 4;

    /// <summary>The SSH receive window shared by stdout and stderr on each management channel.</summary>
    private const int ReceiveWindowBytes = 256 * 1024;

    /// <summary>The maximum stdout bytes, including HTTP headers and chunk framing.</summary>
    private const int MaxStdoutBytes = SshApiProtocol.MaxResponseBytes + (1024 * 1024);

    /// <summary>The maximum diagnostic bytes on the SSH extended output stream.</summary>
    private const int MaxStderrBytes = 32 * 1024;

    /// <summary>The bounded time allowed for authentication and SSH channel control.</summary>
    private static readonly TimeSpan s_connectTimeout = TimeSpan.FromSeconds(15);

    /// <summary>The authenticated SSH.NET connection.</summary>
    private readonly SshClient _client;

    /// <summary>Admits a bounded number of callers before any blocking SSH.NET channel setup.</summary>
    private readonly SemaphoreSlim _channelSlots = new(MaxManagementChannels, MaxManagementChannels);

    /// <summary>The single authentication method used by the SSH client.</summary>
    private readonly PrivateKeyAuthenticationMethod _authentication;

    /// <summary>Initializes a connection that owns its SSH client and authentication method.</summary>
    /// <param name="client">The connected client.</param>
    /// <param name="authentication">Its public-key authentication method.</param>
    private SshApiConnection(SshClient client, PrivateKeyAuthenticationMethod authentication)
    {
        _client = client;
        _authentication = authentication;
    }

    /// <inheritdoc/>
    public bool IsConnected
    {
        get
        {
            return _client.IsConnected;
        }
    }

    /// <summary>Authenticates the configured account against a locally provisioned host key pin.</summary>
    /// <param name="profile">The validated connection profile.</param>
    /// <param name="passphrase">The ephemeral passphrase for a local private key file.</param>
    /// <param name="cancellationToken">The token that cancels connection setup.</param>
    /// <returns>The authenticated SSH connection.</returns>
    /// <exception cref="DaemonClientException">The credential or SSH host could not be verified.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled connection setup.</exception>
    public static async Task<ISshApiConnection> ConnectAsync(
        ClientConnectionProfile profile,
        string? passphrase,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(s_connectTimeout);
        var token = deadline.Token;
        var hostPin = ParseFingerprint(profile.SshHostKeyFingerprint);
        using var privateKey = string.IsNullOrWhiteSpace(profile.SshIdentityFile)
            ? null
            : await Task.Run(() => LoadPrivateKey(profile.SshIdentityFile, passphrase), token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        IPrivateKeySource selectedKey = privateKey is null
            ? await GetAgentKeyAsync(profile.SshAgentKeyFingerprint!, token).ConfigureAwait(false)
            : privateKey;
        var authentication = new PrivateKeyAuthenticationMethod(profile.SshUser, SshAlgorithmPolicy.RestrictKey(selectedKey));
        var connectionInfo = new ConnectionInfo(profile.SshHost, profile.SshPort, profile.SshUser, authentication)
        {
            Timeout = s_connectTimeout,
            MaxSessions = MaxManagementChannels
        };
        SshAlgorithmPolicy.Apply(connectionInfo);
        var client = new SshClient(connectionInfo)
        {
            KeepAliveInterval = TimeSpan.FromSeconds(15)
        };
        var hostVerified = false;
        var hostRejected = false;
        client.HostKeyReceived += (_, args) =>
        {
            var actual = SHA256.HashData(args.HostKey);
            args.CanTrust = CryptographicOperations.FixedTimeEquals(hostPin, actual);
            hostRejected = !args.CanTrust;
            hostVerified = args.CanTrust;
        };

        try
        {
            await client.ConnectAsync(token).ConfigureAwait(false);
            if (!hostVerified)
            {
                throw new DaemonClientException("ssh_host_key_mismatch", "The SSH host key could not be verified.");
            }

            return new SshApiConnection(client, authentication);
        }
        catch (Exception exception)
        {
            client.Dispose();
            authentication.Dispose();

            if (hostRejected)
            {
                throw new DaemonClientException("ssh_host_key_mismatch", "The SSH host key does not match its locally configured fingerprint.");
            }

            if (exception is SshAuthenticationException)
            {
                throw new DaemonClientException("ssh_authentication_failed", "The SSH server rejected the selected credential.", exception);
            }

            if (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new DaemonClientException("ssh_connect_timeout", "Timed out connecting to the SSH server.", exception);
            }

            throw;
        }
    }

    /// <summary>Checks and decodes a canonical OpenSSH SHA256 fingerprint.</summary>
    /// <param name="fingerprint">The SHA256 prefix followed by an unpadded base64 digest.</param>
    /// <returns>The 32-byte SHA-256 digest.</returns>
    /// <exception cref="DaemonClientException">The fingerprint is absent or malformed.</exception>
    internal static byte[] ParseFingerprint(string fingerprint)
    {
        const string Prefix = "SHA256:";
        if (fingerprint is { Length: 50 } && fingerprint.StartsWith(Prefix, StringComparison.Ordinal))
        {
            var digest = new byte[32];
            if (Convert.TryFromBase64String(fingerprint[Prefix.Length..] + "=", digest, out var length) &&
                length == digest.Length && string.Equals(FormatFingerprint(digest), fingerprint, StringComparison.Ordinal))
            {
                return digest;
            }
        }

        throw new DaemonClientException(
            "invalid_ssh_fingerprint",
            "An OpenSSH SHA256 fingerprint is required.");
    }

    /// <summary>Formats a SHA-256 digest in OpenSSH fingerprint notation.</summary>
    /// <param name="digest">The SHA-256 digest.</param>
    /// <returns>The SHA256 prefix and unpadded standard base64 digest.</returns>
    private static string FormatFingerprint(byte[] digest)
    {
        return "SHA256:" + Convert.ToBase64String(digest).TrimEnd('=');
    }

    /// <summary>Loads exactly one local private key file.</summary>
    /// <param name="path">The path selected in the local connection profile.</param>
    /// <param name="passphrase">The transient passphrase supplied by the operator.</param>
    /// <returns>The private-key source.</returns>
    /// <exception cref="DaemonClientException">The key file could not be read or unlocked.</exception>
    internal static PrivateKeyFile LoadPrivateKey(string path, string? passphrase)
    {
        try
        {
            return new PrivateKeyFile(path, passphrase);
        }
        catch (SshPassPhraseNullOrEmptyException exception) when (string.IsNullOrEmpty(passphrase))
        {
            throw new DaemonClientException("ssh_key_passphrase_required", "The selected SSH private key requires a passphrase.", exception);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SshException or CryptographicException or FormatException or ArgumentException or Org.BouncyCastle.Crypto.CryptoException or Org.BouncyCastle.Security.GeneralSecurityException)
        {
            throw new DaemonClientException("ssh_key_unavailable", "The selected SSH private key could not be read or unlocked.", exception);
        }
    }

    /// <summary>Chooses a single identity from the local SSH agent by its public-key fingerprint.</summary>
    /// <param name="fingerprint">The selected agent identity fingerprint.</param>
    /// <param name="cancellationToken">The token that cancels the local agent request.</param>
    /// <returns>The matched identity that delegates signing to the agent.</returns>
    /// <exception cref="DaemonClientException">The agent or selected identity is unavailable.</exception>
    /// <exception cref="OperationCanceledException">The request to the agent was canceled.</exception>
    private static async Task<IPrivateKeySource> GetAgentKeyAsync(string fingerprint, CancellationToken cancellationToken)
    {
        var expected = ParseFingerprint(fingerprint);
        SshAgentPrivateKey[] identities;
        try
        {
            var agent = new SshAgent(s_connectTimeout);
            identities = await agent.RequestIdentitiesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SshAgentException or System.Net.Sockets.SocketException or TimeoutException)
        {
            throw new DaemonClientException("ssh_agent_unavailable", "The local SSH agent is unavailable.", exception);
        }

        foreach (var identity in identities)
        {
            if (identity.HostKeyAlgorithms.Any(algorithm =>
                    CryptographicOperations.FixedTimeEquals(SHA256.HashData(algorithm.Data), expected)))
            {
                return identity;
            }
        }

        throw new DaemonClientException("ssh_agent_key_missing", "The selected SSH key is not present in the local agent.");
    }

    /// <inheritdoc/>
    public async ValueTask<Stream> OpenStreamAsync(CancellationToken cancellationToken)
    {
        await _channelSlots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // The library opens its channel and sends its exec request synchronously.
            return await Task.Run<Stream>(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var command = _client.CreateCommand(SshApiProtocol.RemoteCommand);
                try
                {
                    command.LimitOutput(MaxStdoutBytes, MaxStderrBytes, ReceiveWindowBytes);
                    var completion = command.ExecuteAsync();
                    return new SshCommandStream(command, completion, () => _channelSlots.Release(), cancellationToken);
                }
                catch
                {
                    command.Dispose();
                    throw;
                }
            }, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _channelSlots.Release();
            throw;
        }
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        try
        {
            _client.Dispose();
        }
        finally
        {
            _authentication.Dispose();
        }
    }
}
