namespace Dn42Daemon.Contracts.Models;


/// <summary>
/// Root configuration document for the daemon.
/// </summary>
public sealed class DaemonConfiguration
{
    /// <summary>
    /// Gets or initializes the schema version of the document.
    /// </summary>
    public int SchemaVersion { get; set; } = SchemaVersions.DaemonConfig;

    /// <summary>
    /// Gets or initializes the node name.
    /// </summary>
    public required string NodeName { get; init; }

    /// <summary>
    /// Gets or sets the application roles granted to local SSH accounts.
    /// </summary>
    public SshAccessOptions SshAccess { get; set; } = new();

    /// <summary>
    /// Gets or initializes the persistent storage options.
    /// </summary>
    public StorageOptions Storage { get; init; } = new();

    /// <summary>
    /// Gets or initializes the BIRD-related data or options.
    /// </summary>
    public BirdOptions Bird { get; init; } = new();

    /// <summary>
    /// Gets or initializes the network management options.
    /// </summary>
    public NetworkOptions Network { get; init; } = new();

    /// <summary>
    /// Gets or initializes the security options.
    /// </summary>
    public SecurityOptions Security { get; init; } = new();

    /// <summary>
    /// Gets or initializes the audit anchoring options.
    /// </summary>
    public AuditAnchorOptions AuditAnchor { get; init; } = new();

    /// <summary>
    /// Gets or initializes the external tool options.
    /// </summary>
    public ToolOptions Tools { get; init; } = new();

    /// <summary>
    /// Gets or initializes the logging options.
    /// </summary>
    public LoggingOptions Logging { get; init; } = new();
}

/// <summary>
/// Options controlling persistent state storage.
/// </summary>
public sealed class StorageOptions
{
    /// <summary>
    /// Gets or initializes the root directory.
    /// </summary>
    public string Root { get; init; } = "/var/lib/dn42-daemon";

    /// <summary>
    /// Gets or initializes the directory for runtime files.
    /// </summary>
    public string RuntimeDirectory { get; init; } = "/run/dn42-daemon";

    /// <summary>
    /// Gets or initializes the number of generations to retain.
    /// </summary>
    public int KeepGenerations { get; init; } = 10;

    /// <summary>
    /// Gets or initializes the maximum total size of stored blobs in bytes.
    /// </summary>
    public long MaxTotalBytes { get; init; } = 536_870_912;
}

/// <summary>
/// Options controlling BIRD integration.
/// </summary>
public sealed class BirdOptions
{
    /// <summary>
    /// Gets or initializes whether the item is enabled.
    /// </summary>
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Gets whether the daemon starts the host BIRD service after restoring managed network resources.
    /// </summary>
    public bool ManageService { get; init; } = true;

    /// <summary>
    /// Gets or initializes the path to the executable.
    /// </summary>
    public string Binary { get; init; } = "/usr/sbin/bird";

    /// <summary>
    /// Gets or initializes the path to the control executable.
    /// </summary>
    public string Ctl { get; init; } = "/usr/sbin/birdc";

    /// <summary>Gets or sets the BIRD Unix socket used for read-only queries.</summary>
    public string QuerySocketPath { get; set; } = "/run/bird/bird.ctl";

    /// <summary>Gets or sets the interval between scheduled snapshot refreshes, in seconds.</summary>
    public int QueryRefreshSeconds { get; set; } = 15;

    /// <summary>
    /// Gets or initializes the root directory.
    /// </summary>
    public string Root { get; init; } = "/etc/bird";

    /// <summary>
    /// Gets or initializes the name of the configuration file.
    /// </summary>
    public string ConfigFile { get; init; } = "bird.conf";

    /// <summary>
    /// Gets or initializes the directory containing BIRD block files.
    /// </summary>
    public string BlocksDirectory { get; init; } = "blocks";

    /// <summary>
    /// Gets or initializes the directory containing BIRD asset files.
    /// </summary>
    public string AssetsDirectory { get; init; } = "assets";

    /// <summary>
    /// Gets or initializes the reload timeout in seconds.
    /// </summary>
    public int ReloadTimeoutSeconds { get; init; } = 30;

    /// <summary>
    /// Gets or initializes the validation timeout in seconds.
    /// </summary>
    public int ValidationTimeoutSeconds { get; init; } = 15;

    /// <summary>
    /// Gets or sets exact root-managed host files permitted as BIRD include inputs.
    /// </summary>
    public List<string> AllowedNodeIncludes { get; set; } = [];

    /// <summary>
    /// Gets or sets the local group allowed to read the installed BIRD configuration.
    /// </summary>
    public string ConfigReadGroup { get; set; } = "bird";
}

/// <summary>
/// Options controlling network resource management.
/// </summary>
public sealed class NetworkOptions
{
    /// <summary>
    /// Gets or initializes the backend name.
    /// </summary>
    public string Backend { get; init; } = "ifupdown";

    /// <summary>
    /// Gets or initializes the commit-confirm timeout in seconds.
    /// </summary>
    public int CommitConfirmSeconds { get; set; } = 120;

    /// <summary>
    /// Gets or initializes the interval between reconciliations in seconds.
    /// </summary>
    public int ReconcileSeconds { get; init; } = 60;

    /// <summary>
    /// Gets or initializes the path to the interfaces configuration file.
    /// </summary>
    public string InterfacesFile { get; init; } = "/etc/network/interfaces";

    /// <summary>
    /// Gets or initializes the directory holding interface configuration fragments.
    /// </summary>
    public string InterfacesDirectory { get; init; } = "/etc/network/interfaces.d";

    /// <summary>
    /// Gets or initializes the directory containing if-up hooks.
    /// </summary>
    public string IfUpDirectory { get; init; } = "/etc/network/if-up.d";
}

/// <summary>
/// Options controlling the local API request size and the optional audit signer.
/// </summary>
public sealed class SecurityOptions
{
    /// <summary>
    /// Gets or sets the maximum local HTTP request body size in bytes.
    /// </summary>
    public int MaxBodyBytes { get; set; } = 8_388_608;

    /// <summary>
    /// Gets or sets the dedicated GPG home directory used for audit anchoring.
    /// </summary>
    public string GpgHome { get; set; } = "gnupg";

    /// <summary>
    /// Gets or sets the path to the gpg executable used for audit anchoring.
    /// </summary>
    public string GpgBinary { get; set; } = "gpg";
}

/// <summary>
/// Configures application access for dedicated SSH login accounts.
/// </summary>
public sealed class SshAccessOptions
{
    /// <summary>
    /// Gets or sets the explicitly permitted principals. An empty list denies application access.
    /// </summary>
    public List<SshAccessPrincipal> Principals { get; set; } = [];
}

/// <summary>
/// Assigns an application role to one Linux account.
/// </summary>
public sealed class SshAccessPrincipal
{
    /// <summary>
    /// Gets or initializes the non-root Linux user identifier expected on the local connection.
    /// </summary>
    public required uint Uid { get; init; }

    /// <summary>
    /// Gets or initializes the local account name that must resolve to the configured UID.
    /// </summary>
    public required string Account { get; init; }

    /// <summary>
    /// Gets or initializes the application role, either ReadOnly or Admin.
    /// </summary>
    public required string Role { get; init; }
}

/// <summary>
/// Paths to external command-line tools used by the daemon.
/// </summary>
public sealed class ToolOptions
{
    /// <summary>
    /// Gets or initializes the path to the ip executable.
    /// </summary>
    public string IpBinary { get; init; } = "ip";

    /// <summary>
    /// Gets or initializes the path to the wg executable.
    /// </summary>
    public string WgBinary { get; init; } = "wg";

    /// <summary>
    /// Gets or initializes the path to the shell executable.
    /// </summary>
    public string ShBinary { get; init; } = "sh";

    /// <summary>
    /// Gets or initializes the path to the ifup executable.
    /// </summary>
    public string IfUpBinary { get; init; } = "ifup";

    /// <summary>
    /// Gets or initializes the path to the ifquery executable.
    /// </summary>
    public string IfQueryBinary { get; init; } = "ifquery";
}

/// <summary>
/// Options controlling log output.
/// </summary>
public sealed class LoggingOptions
{
    /// <summary>
    /// Gets or initializes the minimum log level.
    /// </summary>
    public string Level { get; init; } = "Information";
}
