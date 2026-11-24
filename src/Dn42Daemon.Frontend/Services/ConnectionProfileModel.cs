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
        public const string DefaultBaseUrl = "http://127.0.0.1:8787/";
        public const int DefaultSshPort = 22;
        public const int DefaultRemotePort = 8787;

        public string NodeName { get; init; } = string.Empty;

        public string BaseUrl { get; init; } = DefaultBaseUrl;

        public bool UseSshTunnel { get; init; }

        public string SshHost { get; init; } = string.Empty;

        public string SshUser { get; init; } = string.Empty;

        public int SshPort { get; init; } = DefaultSshPort;

        public int RemotePort { get; init; } = DefaultRemotePort;

        public string SshPrincipal { get; init; } = string.Empty;

        public string SshPrivateKeyPath { get; init; } = string.Empty;

        public AuthenticationMethod AuthenticationMethod { get; init; } = AuthenticationMethod.OpenPgp;

        public string PinnedPgpFingerprint { get; init; } = string.Empty;

        public string PinnedPgpPublicKeyArmored { get; init; } = string.Empty;

        public string AdminSecretKeyPath { get; init; } = string.Empty;
    }
}
