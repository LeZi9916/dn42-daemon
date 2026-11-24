using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// Session lifetime and validation configuration. Durations map to the daemon's security
    /// options (session idle minutes, session max hours, clock skew seconds).
    /// </summary>
    public sealed class SessionServiceOptions
    {
        /// <summary>
        /// Gets the node name bound into the canonical handshake. Required.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets the identity returned to clients. Defaults to <see cref="NodeName"/>.
        /// </summary>
        public string? ServerIdentity { get; init; }

        public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(15);

        public TimeSpan MaxLifetime { get; init; } = TimeSpan.FromHours(8);

        public TimeSpan ClockSkew { get; init; } = TimeSpan.FromSeconds(60);

        public TimeSpan MaxHandshakeLifetime { get; init; } =
            TimeSpan.FromSeconds(ProtocolConstants.MaxHandshakeLifetimeSeconds);

        public TimeSpan ReplayWindow { get; init; } =
            TimeSpan.FromMinutes(ProtocolConstants.ReplayWindowMinutes);

        public int MaxSessions { get; init; } = 256;

        /// <summary>
        /// Gets the SSHSIG namespace required on client signatures. Defaults to "dn42-daemon".
        /// </summary>
        public string SshSignatureNamespace { get; init; } = "dn42-daemon";

        /// <summary>
        /// Gets the optional daemon key fingerprint used to detach-sign canonical responses. When
        /// unset, <see cref="SessionResponse.Signature"/> is left empty.
        /// </summary>
        public string? ServerSigningFingerprint { get; init; }

        public int MaxSignatureBytes { get; init; } = 65_536;

        public int MaxEncryptedSessionKeyBytes { get; init; } = 262_144;

        public int MaxPayloadBytes { get; init; } = 8_388_608;
    }
}
