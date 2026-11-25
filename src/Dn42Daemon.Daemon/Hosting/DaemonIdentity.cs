using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Daemon.Hosting
{
    /// <summary>
    /// Describes the identity and authentication capabilities published by a daemon node.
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
        /// Gets or initializes the armored PGP fingerprint of the node identity.
        /// </summary>
        public string PgpFingerprint { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the ASCII-armored PGP public key of the node identity.
        /// </summary>
        public string PgpPublicKeyArmored { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the authentication methods supported by the node.
        /// </summary>
        public List<AuthenticationMethod> AuthMethods { get; init; } = [];
    }
}
