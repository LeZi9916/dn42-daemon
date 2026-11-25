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

        /// <summary>Gets the idle duration after which a session is removed.</summary>
        public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromMinutes(15);

        /// <summary>Gets the maximum total lifetime of a session.</summary>
        public TimeSpan MaxLifetime { get; init; } = TimeSpan.FromHours(8);

        /// <summary>Gets the allowed clock skew when validating handshake timestamps.</summary>
        public TimeSpan ClockSkew { get; init; } = TimeSpan.FromSeconds(60);

        /// <summary>Gets the maximum allowed validity period of a client handshake.</summary>
        public TimeSpan MaxHandshakeLifetime { get; init; } =
            TimeSpan.FromSeconds(ProtocolConstants.MaxHandshakeLifetimeSeconds);

        /// <summary>Gets the duration for which session identifiers and signatures are replay-checked.</summary>
        public TimeSpan ReplayWindow { get; init; } =
            TimeSpan.FromMinutes(ProtocolConstants.ReplayWindowMinutes);

        /// <summary>Gets the maximum number of concurrent live sessions.</summary>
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

        /// <summary>Gets the maximum accepted client signature size in bytes.</summary>
        public int MaxSignatureBytes { get; init; } = 65_536;

        /// <summary>Gets the maximum accepted encrypted session key size in bytes.</summary>
        public int MaxEncryptedSessionKeyBytes { get; init; } = 262_144;

        /// <summary>Gets the maximum accepted envelope payload size in bytes.</summary>
        public int MaxPayloadBytes { get; init; } = 8_388_608;
    }
}
