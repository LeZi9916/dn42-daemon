using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Persisted connection profile. It deliberately contains only non-secret material: node
    /// address, SSH coordinates, file paths, the pinned PGP fingerprint and the pinned public key.
    /// Passphrases and private key contents are never part of this type.
    /// </summary>
    public sealed class ConnectionProfileModel
    {
        /// <summary>
        /// Defines the default Base Url constant.
        /// </summary>
        public const string DefaultBaseUrl = "http://127.0.0.1:8787/";
        /// <summary>
        /// Defines the default Ssh Port constant.
        /// </summary>
        public const int DefaultSshPort = 22;
        /// <summary>
        /// Defines the default Remote Port constant.
        /// </summary>
        public const int DefaultRemotePort = 8787;

        /// <summary>
        /// Gets or sets the node Name.
        /// </summary>
        public string NodeName { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the base Url.
        /// </summary>
        public string BaseUrl { get; init; } = DefaultBaseUrl;

        /// <summary>
        /// Gets or sets a value indicating whether use Ssh Tunnel.
        /// </summary>
        public bool UseSshTunnel { get; init; }

        /// <summary>
        /// Gets or sets the ssh Host.
        /// </summary>
        public string SshHost { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the ssh User.
        /// </summary>
        public string SshUser { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the ssh Port.
        /// </summary>
        public int SshPort { get; init; } = DefaultSshPort;

        /// <summary>
        /// Gets or sets the remote Port.
        /// </summary>
        public int RemotePort { get; init; } = DefaultRemotePort;

        /// <summary>
        /// Gets or sets the ssh Principal.
        /// </summary>
        public string SshPrincipal { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the ssh Private Key Path.
        /// </summary>
        public string SshPrivateKeyPath { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the authentication Method.
        /// </summary>
        public AuthenticationMethod AuthenticationMethod { get; init; } = AuthenticationMethod.OpenPgp;

        /// <summary>
        /// Gets or sets the pinned Pgp Fingerprint.
        /// </summary>
        public string PinnedPgpFingerprint { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the pinned Pgp Public Key Armored.
        /// </summary>
        public string PinnedPgpPublicKeyArmored { get; init; } = string.Empty;

        /// <summary>
        /// Gets or sets the admin Secret Key Path.
        /// </summary>
        public string AdminSecretKeyPath { get; init; } = string.Empty;
    }
}
