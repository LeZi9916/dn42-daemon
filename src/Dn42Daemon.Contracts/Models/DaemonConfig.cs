namespace Dn42Daemon.Contracts.Models
{

    /// <summary>
    /// Root configuration document for the daemon.
    /// </summary>
    public sealed class DaemonConfiguration
    {
        /// <summary>
        /// Gets or initializes the schema version of the document.
        /// </summary>
        public int SchemaVersion { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the node name.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets or initializes the HTTP listen addresses.
        /// </summary>
        public List<string> Listen { get; init; } = ["http://127.0.0.1:8787"];

        /// <summary>
        /// Gets or initializes the CIDRs allowed to access the API.
        /// </summary>
        public List<string> AllowedCidrs { get; init; } = ["127.0.0.1/32", "::1/128"];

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
        /// Gets or initializes the path to the executable.
        /// </summary>
        public string Binary { get; init; } = "/usr/sbin/bird";

        /// <summary>
        /// Gets or initializes the path to the control executable.
        /// </summary>
        public string Ctl { get; init; } = "/usr/sbin/birdc";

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
        public int CommitConfirmSeconds { get; init; } = 120;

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
    /// Options controlling sessions, request limits and trusted keys.
    /// </summary>
    public sealed class SecurityOptions
    {
        /// <summary>
        /// Gets or initializes the idle session timeout in minutes.
        /// </summary>
        public int SessionIdleMinutes { get; init; } = 15;

        /// <summary>
        /// Gets or initializes the maximum session lifetime in hours.
        /// </summary>
        public int SessionMaxHours { get; init; } = 8;

        /// <summary>
        /// Gets or initializes the tolerated clock skew in seconds.
        /// </summary>
        public int ClockSkewSeconds { get; init; } = 60;

        /// <summary>
        /// Gets or initializes the maximum HTTP request body size in bytes.
        /// </summary>
        public int MaxBodyBytes { get; init; } = 8_388_608;

        /// <summary>
        /// Gets or initializes the directory containing trusted keys.
        /// </summary>
        public string TrustedRoot { get; init; } = "trusted";

        /// <summary>
        /// Gets or initializes the dedicated GPG home directory.
        /// </summary>
        public string GpgHome { get; init; } = "gnupg";

        /// <summary>
        /// Gets or initializes the path to the gpg executable.
        /// </summary>
        public string GpgBinary { get; init; } = "gpg";

        /// <summary>
        /// Gets or initializes the path to the ssh-keygen executable.
        /// </summary>
        public string SshKeygenBinary { get; init; } = "ssh-keygen";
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
}
