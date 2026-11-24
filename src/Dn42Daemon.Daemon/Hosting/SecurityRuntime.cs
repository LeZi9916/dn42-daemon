using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Security.Gpg;
using Dn42Daemon.Security.Processes;
using Dn42Daemon.Security.Sessions;
using Dn42Daemon.Security.Ssh;
using Dn42Daemon.Security.Trust;

namespace Dn42Daemon.Daemon.Hosting
{
    public sealed class SecurityRuntime : IDisposable
    {
        public ISessionService? Sessions { get; init; }

        public TrustStore? Trust { get; init; }

        public GpgService? Gpg { get; init; }

        public static async Task<SecurityRuntime> CreateAsync(
            DaemonConfiguration configuration,
            DaemonIdentity identity,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(identity);

            if (string.IsNullOrWhiteSpace(identity.PgpFingerprint) ||
                string.IsNullOrWhiteSpace(identity.PgpPublicKeyArmored))
            {
                return new SecurityRuntime();
            }

            var trustRoot = Path.Combine(configuration.Storage.Root, configuration.Security.TrustedRoot);
            Directory.CreateDirectory(trustRoot);
            var trust = new TrustStore(trustRoot);
            await trust.LoadAsync(cancellationToken).ConfigureAwait(false);

            var runner = new ExternalProcessRunner();
            var gpgHome = Path.Combine(configuration.Storage.Root, configuration.Security.GpgHome);
            Directory.CreateDirectory(gpgHome);
            var gpg = new GpgService(
                runner,
                new GpgOptions
                {
                    BinaryPath = configuration.Security.GpgBinary,
                    HomeDirectory = gpgHome,
                    Timeout = TimeSpan.FromSeconds(30)
                });
            var ssh = new SshKeygenService(
                runner,
                new SshKeygenOptions
                {
                    BinaryPath = configuration.Security.SshKeygenBinary,
                    Timeout = TimeSpan.FromSeconds(15)
                });

            var options = new SessionServiceOptions
            {
                NodeName = configuration.NodeName,
                ServerIdentity = "pgp:" + identity.PgpFingerprint,
                IdleTimeout = TimeSpan.FromMinutes(configuration.Security.SessionIdleMinutes),
                MaxLifetime = TimeSpan.FromHours(configuration.Security.SessionMaxHours),
                ClockSkew = TimeSpan.FromSeconds(configuration.Security.ClockSkewSeconds),
                ServerSigningFingerprint = identity.PgpFingerprint
            };

            var sessions = new SessionService(trust, gpg, ssh, options);
            return new SecurityRuntime
            {
                Sessions = sessions,
                Trust = trust,
                Gpg = gpg
            };
        }

        public void Dispose()
        {
            Trust?.Dispose();
        }
    }
}
