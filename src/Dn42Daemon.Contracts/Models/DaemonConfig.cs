namespace Dn42Daemon.Contracts.Models
{

    public sealed class DaemonConfiguration
    {
        public int SchemaVersion { get; init; } = 1;

        public required string NodeName { get; init; }

        public List<string> Listen { get; init; } = ["http://127.0.0.1:8787"];

        public List<string> AllowedCidrs { get; init; } = ["127.0.0.1/32", "::1/128"];

        public StorageOptions Storage { get; init; } = new();

        public BirdOptions Bird { get; init; } = new();

        public NetworkOptions Network { get; init; } = new();

        public SecurityOptions Security { get; init; } = new();

        public AuditAnchorOptions AuditAnchor { get; init; } = new();

        public ToolOptions Tools { get; init; } = new();

        public LoggingOptions Logging { get; init; } = new();
    }

    public sealed class StorageOptions
    {
        public string Root { get; init; } = "/var/lib/dn42-daemon";

        public string RuntimeDirectory { get; init; } = "/run/dn42-daemon";

        public int KeepGenerations { get; init; } = 10;

        public long MaxTotalBytes { get; init; } = 536_870_912;
    }

    public sealed class BirdOptions
    {
        public bool Enabled { get; init; } = true;

        public string Binary { get; init; } = "/usr/sbin/bird";

        public string Ctl { get; init; } = "/usr/sbin/birdc";

        public string Root { get; init; } = "/etc/bird";

        public string ConfigFile { get; init; } = "bird.conf";

        public string BlocksDirectory { get; init; } = "blocks";

        public string AssetsDirectory { get; init; } = "assets";

        public int ReloadTimeoutSeconds { get; init; } = 30;

        public int ValidationTimeoutSeconds { get; init; } = 15;
    }

    public sealed class NetworkOptions
    {
        public string Backend { get; init; } = "ifupdown";

        public int CommitConfirmSeconds { get; init; } = 120;

        public int ReconcileSeconds { get; init; } = 60;

        public string InterfacesFile { get; init; } = "/etc/network/interfaces";

        public string InterfacesDirectory { get; init; } = "/etc/network/interfaces.d";

        public string IfUpDirectory { get; init; } = "/etc/network/if-up.d";
    }

    public sealed class SecurityOptions
    {
        public int SessionIdleMinutes { get; init; } = 15;

        public int SessionMaxHours { get; init; } = 8;

        public int ClockSkewSeconds { get; init; } = 60;

        public int MaxBodyBytes { get; init; } = 8_388_608;

        public string TrustedRoot { get; init; } = "trusted";

        public string GpgHome { get; init; } = "gnupg";

        public string GpgBinary { get; init; } = "gpg";

        public string SshKeygenBinary { get; init; } = "ssh-keygen";
    }

    public sealed class ToolOptions
    {
        public string IpBinary { get; init; } = "ip";

        public string WgBinary { get; init; } = "wg";

        public string ShBinary { get; init; } = "sh";

        public string IfUpBinary { get; init; } = "ifup";

        public string IfQueryBinary { get; init; } = "ifquery";
    }

    public sealed class LoggingOptions
    {
        public string Level { get; init; } = "Information";
    }
}
