using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Admin;
using Dn42Daemon.Daemon.Api;
using Dn42Daemon.Daemon.Apply;
using Dn42Daemon.Daemon.Audit;
using Dn42Daemon.Daemon.LocalControl;
using Dn42Daemon.Daemon.Versioning;
using Dn42Daemon.Security.Gpg;
using Dn42Daemon.Security.Processes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dn42Daemon.Daemon.Hosting
{
    /// <summary>
    /// Hosts the daemon HTTP API and its background services.
    /// </summary>
    public static partial class DaemonHost
    {
        /// <summary>
        /// Initializes all daemon services and runs the HTTP server until shutdown.
        /// </summary>
        /// <param name="configuration">The daemon configuration.</param>
        /// <param name="identity">The initialized node identity.</param>
        /// <param name="cancellationToken">Token used to stop the daemon.</param>
        /// <returns>A task that completes when the daemon has shut down.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
        public static async Task RunAsync(
            DaemonConfiguration configuration,
            DaemonIdentity identity,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(identity);

            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
            {
                Args = [],
                ApplicationName = typeof(DaemonHost).Assembly.GetName().Name
            });

            builder.Logging.ClearProviders();
            builder.Logging.AddSimpleConsole(options =>
            {
                options.SingleLine = true;
                options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ ";
                options.UseUtcTimestamp = true;
            });
            builder.WebHost.UseUrls([.. configuration.Listen]);
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Limits.MaxRequestBodySize = configuration.Security.MaxBodyBytes;
                options.AddServerHeader = false;
            });

            var app = builder.Build();
            var stateStore = new StateStore(configuration.Storage.Root);
            using var securityRuntime = await SecurityRuntime.CreateAsync(configuration, identity, cancellationToken)
                .ConfigureAwait(false);
            var processRunner = new ProcessRunner();
            var operationManager = new OperationManager();
            await using var applyCoordinator = new ApplyCoordinator(
                configuration,
                stateStore,
                processRunner,
                operationManager,
                app.Services.GetRequiredService<ILogger<ApplyCoordinator>>());
            await applyCoordinator.InitializeAsync(cancellationToken).ConfigureAwait(false);
            await using var reconcileService = new ReconcileService(
                applyCoordinator,
                configuration,
                app.Services.GetRequiredService<ILogger<ReconcileService>>());
            reconcileService.Start();
            var birdStatusReader = new BirdStatusReader(
                processRunner,
                configuration.Bird.Ctl,
                null,
                TimeSpan.FromSeconds(5));
            var historyStore = new HistoryStore(configuration.Storage.Root);
            var auditLog = new AuditLog(configuration.Storage.Root);
            await using var auditAnchorService = new AuditAnchorService(
                configuration,
                identity,
                auditLog,
                securityRuntime.Gpg,
                app.Services.GetRequiredService<ILogger<AuditAnchorService>>());
            auditAnchorService.Start();
            var ipAccessControl = new IpAccessControl(configuration.AllowedCidrs);
            var diagnostics = new DiagnosticsService(configuration, stateStore, securityRuntime.Trust);
            TrustAdminService? trustAdmin = null;
            if (securityRuntime.Trust is not null)
            {
                var gpgKeyManager = new GpgKeyManager(
                    new ExternalProcessRunner(),
                    new GpgOptions
                    {
                        BinaryPath = configuration.Security.GpgBinary,
                        HomeDirectory = Path.Combine(configuration.Storage.Root, configuration.Security.GpgHome),
                        Timeout = TimeSpan.FromSeconds(30)
                    });
                trustAdmin = new TrustAdminService(
                    securityRuntime.Trust,
                    (armored, token) => gpgKeyManager.ImportPublicKeyAsync(armored, token));
            }

            var router = new ApiRouter(
                configuration,
                identity,
                ipAccessControl,
                securityRuntime.Sessions,
                stateStore,
                applyCoordinator,
                birdStatusReader,
                historyStore,
                auditLog,
                app.Services.GetRequiredService<ILogger<ApiRouter>>(),
                diagnostics,
                trustAdmin);

            var controlSocketPath = Path.Combine(configuration.Storage.RuntimeDirectory, "control.sock");
            await using var controlServer = new ControlSocketServer(
                controlSocketPath,
                new LocalControlHandler(applyCoordinator, stateStore),
                app.Services.GetRequiredService<ILogger<ControlSocketServer>>());
            await controlServer.StartAsync(cancellationToken).ConfigureAwait(false);

            app.Run(router.HandleAsync);

            LogStarting(
                app.Logger,
                DaemonVersionInfo.Version,
                configuration.NodeName,
                configuration.Listen.Count);

            await app.StartAsync(cancellationToken).ConfigureAwait(false);
            await app.WaitForShutdownAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Logs the daemon startup context at information level.
        /// </summary>
        /// <param name="logger">The logger used to write the entry.</param>
        /// <param name="version">The daemon version.</param>
        /// <param name="nodeName">The node name.</param>
        /// <param name="listenerCount">The number of configured listeners.</param>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "dn42-daemon {Version} starting for node {NodeName} with {ListenerCount} listener(s)")]
        private static partial void LogStarting(
            ILogger logger,
            string version,
            string nodeName,
            int listenerCount);
    }
}
