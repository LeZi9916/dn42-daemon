namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Stores local SSH connection settings for a project node without storing any key or passphrase.
/// </summary>
public sealed record ConnectionProfileModel
{
    /// <summary>The default SSH server port.</summary>
    public const int DefaultSshPort = 22;

    /// <summary>Gets the node name expected from daemon metadata.</summary>
    public string NodeName { get; init; } = string.Empty;

    /// <summary>Gets the SSH server hostname or IP address.</summary>
    public string SshHost { get; init; } = string.Empty;

    /// <summary>Gets the SSH account used for the node.</summary>
    public string SshUser { get; init; } = string.Empty;

    /// <summary>Gets the SSH server port.</summary>
    public int SshPort { get; init; } = DefaultSshPort;

    /// <summary>Gets the independently verified SSH server host key fingerprint.</summary>
    public string SshHostKeyFingerprint { get; init; } = string.Empty;

    /// <summary>Gets the optional locally selected SSH private key path.</summary>
    public string SshPrivateKeyPath { get; init; } = string.Empty;

    /// <summary>Gets the optional fingerprint of the specific key selected from the local SSH agent.</summary>
    public string SshAgentKeyFingerprint { get; init; } = string.Empty;
}
