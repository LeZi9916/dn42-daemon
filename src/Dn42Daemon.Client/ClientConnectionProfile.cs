using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Client
{
    public sealed class ClientConnectionProfile
    {
        public required string NodeName { get; init; }

        public required Uri BaseAddress { get; init; }

        public bool UseSshTunnel { get; init; }

        public string? SshHost { get; init; }

        public string? SshUser { get; init; }

        public int SshPort { get; init; } = 22;

        public string? SshIdentityFile { get; init; }

        public int RemotePort { get; init; } = 8787;

        public required string PinnedPgpFingerprint { get; init; }

        public string? PinnedPgpPublicKeyArmored { get; init; }

        public AuthenticationMethod AuthenticationMethod { get; init; }
    }
}
