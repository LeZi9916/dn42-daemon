namespace Dn42Daemon.Daemon.Hosting;

/// <summary>
/// Describes a daemon node and its optional audit signing identity.
/// </summary>
public sealed class DaemonIdentity
{
    /// <summary>
    /// Gets or initializes the node name.
    /// </summary>
    public required string NodeName { get; init; }

    /// <summary>
    /// Gets or initializes the daemon version reported to clients.
    /// </summary>
    public required string DaemonVersion { get; init; }

    /// <summary>
    /// Gets or initializes the PGP fingerprint used only for audit anchor signing.
    /// </summary>
    public string AuditSigningFingerprint { get; init; } = string.Empty;
}
