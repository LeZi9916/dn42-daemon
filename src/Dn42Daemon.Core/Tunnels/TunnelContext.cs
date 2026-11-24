using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Tunnels
{
    /// <summary>Dependencies shared by all tunnel providers.</summary>
    public sealed class TunnelContext
    {
        public required IProcessRunner ProcessRunner { get; init; }

        /// <summary>
        /// Resolves a secret reference to its value. Return <see langword="null"/> when the secret is not
        /// available. Values are written to a private temporary file and never to process arguments.
        /// </summary>
        public Func<string, string?> SecretResolver { get; init; } = static _ => null;

        public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

        public string IpBinary { get; init; } = "ip";

        public string WgBinary { get; init; } = "wg";

        /// <summary>Directory used for short-lived private WireGuard configuration files.</summary>
        public string RuntimeDirectory { get; init; } = "/run/dn42-daemon";

        public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromSeconds(30);
    }
}
