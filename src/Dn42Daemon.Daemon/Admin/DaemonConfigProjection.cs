using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Daemon.Admin
{
    /// <summary>
    /// Projects the daemon configuration into the read-only view the desktop client displays. Only
    /// paths, toggles and numeric limits are copied; the audit anchor bearer token is deliberately
    /// omitted.
    /// </summary>
    public static class DaemonConfigProjection
    {
        /// <summary>
        /// Builds a client-safe view of the current daemon configuration.
        /// Secrets such as the audit anchor bearer token are excluded from the projection.
        /// </summary>
        /// <param name="configuration">Daemon configuration to project.</param>
        /// <returns>Read-only view containing paths, limits, and feature toggles.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="configuration"/> is null.</exception>
        public static DaemonConfigView Create(DaemonConfiguration configuration)
        {
            ArgumentNullException.ThrowIfNull(configuration);

            return new DaemonConfigView
            {
                SchemaVersion = configuration.SchemaVersion,
                NodeName = configuration.NodeName,
                Listen = [.. configuration.Listen],
                AllowedCidrs = [.. configuration.AllowedCidrs],
                StorageRoot = configuration.Storage.Root,
                RuntimeDirectory = configuration.Storage.RuntimeDirectory,
                KeepGenerations = configuration.Storage.KeepGenerations,
                MaxTotalBytes = configuration.Storage.MaxTotalBytes,
                BirdEnabled = configuration.Bird.Enabled,
                BirdBinary = configuration.Bird.Binary,
                BirdCtl = configuration.Bird.Ctl,
                BirdRoot = configuration.Bird.Root,
                BirdConfigFile = configuration.Bird.ConfigFile,
                BirdReloadTimeoutSeconds = configuration.Bird.ReloadTimeoutSeconds,
                BirdValidationTimeoutSeconds = configuration.Bird.ValidationTimeoutSeconds,
                NetworkBackend = configuration.Network.Backend,
                CommitConfirmSeconds = configuration.Network.CommitConfirmSeconds,
                ReconcileSeconds = configuration.Network.ReconcileSeconds,
                InterfacesFile = configuration.Network.InterfacesFile,
                InterfacesDirectory = configuration.Network.InterfacesDirectory,
                SessionIdleMinutes = configuration.Security.SessionIdleMinutes,
                SessionMaxHours = configuration.Security.SessionMaxHours,
                ClockSkewSeconds = configuration.Security.ClockSkewSeconds,
                MaxBodyBytes = configuration.Security.MaxBodyBytes,
                TrustedRoot = configuration.Security.TrustedRoot,
                GpgBinary = configuration.Security.GpgBinary,
                SshKeygenBinary = configuration.Security.SshKeygenBinary,
                IpBinary = configuration.Tools.IpBinary,
                WgBinary = configuration.Tools.WgBinary,
                LoggingLevel = configuration.Logging.Level,
                AuditAnchorEnabled = configuration.AuditAnchor.Enabled,
                AuditAnchorEndpoint = configuration.AuditAnchor.Enabled
                    ? configuration.AuditAnchor.Endpoint
                    : null,
                AuditAnchorIntervalSeconds = configuration.AuditAnchor.IntervalSeconds
            };
        }
    }
}
