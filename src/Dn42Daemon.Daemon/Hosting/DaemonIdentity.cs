using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Daemon.Hosting
{
    public sealed class DaemonIdentity
    {
        public required string NodeName { get; init; }

        public required string DaemonVersion { get; init; }

        public string PgpFingerprint { get; init; } = string.Empty;

        public string PgpPublicKeyArmored { get; init; } = string.Empty;

        public List<AuthenticationMethod> AuthMethods { get; init; } = [];
    }
}
