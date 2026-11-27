namespace Dn42Daemon.Client;

/// <summary>
/// Contains locally provisioned SSH connection settings for one daemon node.
/// </summary>
public sealed class ClientConnectionProfile
{
    /// <summary>Gets the daemon node name expected after SSH authentication.</summary>
    public required string NodeName { get; init; }

    /// <summary>Gets the SSH server host name or IP address.</summary>
    public required string SshHost { get; init; }

    /// <summary>Gets the SSH account used for API access.</summary>
    public required string SshUser { get; init; }

    /// <summary>Gets the SSH server port.</summary>
    public int SshPort { get; init; } = 22;

    /// <summary>Gets the independently verified SSH host key fingerprint in OpenSSH SHA256 format.</summary>
    public required string SshHostKeyFingerprint { get; init; }

    /// <summary>Gets the optional path to a private key file used to authenticate the SSH account.</summary>
    public string? SshIdentityFile { get; init; }

    /// <summary>Gets the optional OpenSSH SHA256 fingerprint of the single selected local agent identity.</summary>
    public string? SshAgentKeyFingerprint { get; init; }
}
