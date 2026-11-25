using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Security.Gpg;
using Dn42Daemon.Security.Processes;
using Dn42Daemon.Security.Sessions;
using Dn42Daemon.Security.Ssh;
using Dn42Daemon.Security.Trust;

namespace Dn42Daemon.Daemon.Hosting
{
    /// <summary>
    /// Holds the initialized security services used by the daemon.
    /// </summary>
    public sealed class SecurityRuntime : IDisposable
    {
        /// <summary>
        /// Gets or initializes the session service, or null when no node identity is available.
        /// </summary>
        public ISessionService? Sessions { get; init; }

        /// <summary>
        /// Gets or initializes the trust store, or null when security is unavailable.
        /// </summary>
        public TrustStore? Trust { get; init; }

        /// <summary>
        /// Gets or initializes the GPG service, or null when security is unavailable.
        /// </summary>
        public GpgService? Gpg { get; init; }

        /// <summary>
        /// Creates the security runtime from the daemon configuration and node identity.
        /// </summary>
        /// <param name="configuration">The daemon configuration containing security paths and limits.</param>
        /// <param name="identity">The node identity used for signing and trust bootstrap.</param>
        /// <param name="cancellationToken">Token used to cancel initialization.</param>
        /// <returns>A task that resolves to the initialized security runtime.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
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

        /// <summary>
        /// Releases the trust store held by this runtime.
        /// </summary>
        public void Dispose()
        {
            Trust?.Dispose();
        }
    }
}
