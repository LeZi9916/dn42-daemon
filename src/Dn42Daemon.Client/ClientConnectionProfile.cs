using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Client
{
    /// <summary>
    /// Represents the connection settings used to reach a single dn42 daemon node.
    /// </summary>
    public sealed class ClientConnectionProfile
    {
        /// <summary>
        /// Gets the expected node name reported by the daemon during the identity handshake.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets the base HTTP address of the daemon when no SSH tunnel is used.
        /// </summary>
        public required Uri BaseAddress { get; init; }

        /// <summary>
        /// Gets a value indicating whether connections should be routed through an SSH tunnel.
        /// </summary>
        public bool UseSshTunnel { get; init; }

        /// <summary>
        /// Gets the SSH host used to establish the tunnel.
        /// </summary>
        public string? SshHost { get; init; }

        /// <summary>
        /// Gets the SSH user used to establish the tunnel.
        /// </summary>
        public string? SshUser { get; init; }

        /// <summary>
        /// Gets the SSH server port. The default is 22.
        /// </summary>
        public int SshPort { get; init; } = 22;

        /// <summary>
        /// Gets the optional path to the private key file used for SSH authentication.
        /// </summary>
        public string? SshIdentityFile { get; init; }

        /// <summary>
        /// Gets the remote daemon port forwarded by the SSH tunnel. The default is 8787.
        /// </summary>
        public int RemotePort { get; init; } = 8787;

        /// <summary>
        /// Gets the expected OpenPGP fingerprint of the daemon, used to verify its identity.
        /// </summary>
        public required string PinnedPgpFingerprint { get; init; }

        /// <summary>
        /// Gets the optional ASCII-armored OpenPGP public key of the daemon, used when the daemon does not supply it.
        /// </summary>
        public string? PinnedPgpPublicKeyArmored { get; init; }

        /// <summary>
        /// Gets the authentication method used by the client identity.
        /// </summary>
        public AuthenticationMethod AuthenticationMethod { get; init; }
    }
}
