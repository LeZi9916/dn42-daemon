using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Admin;
using Dn42Daemon.Daemon.Api;
using Dn42Daemon.Daemon.Apply;
using Dn42Daemon.Daemon.Bird;
using Dn42Daemon.Daemon.Audit;
using Dn42Daemon.Daemon.LocalControl;
using Dn42Daemon.Daemon.Versioning;
using Dn42Daemon.Security.Gpg;
using Dn42Daemon.Security.Processes;
using Dn42Daemon.Daemon.Configuration;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Dn42Daemon.Daemon.Hosting;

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
    /// <param name="configPath">The root-owned configuration path used for live access reloads.</param>
    /// <param name="cancellationToken">Token used to stop the daemon.</param>
    /// <returns>A task that completes when the daemon has shut down.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is null.</exception>
    /// <exception cref="PlatformNotSupportedException">The operating system is not Linux.</exception>
    /// <exception cref="IOException">The local API or control socket cannot be secured.</exception>
    public static async Task RunAsync(
        DaemonConfiguration configuration,
        DaemonIdentity identity,
        string configPath,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(identity);

        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("The daemon API requires Linux Unix sockets.");
        }

        LinuxLocalSecurity.VerifyStateStorage(configuration.Storage.Root);
        var access = new SshAccessPolicy(configuration.SshAccess, LinuxLocalSecurity.ResolveUserId);
        var (listenerLock, socketGroup) = SshApiSocket.Prepare();
        using var socketLock = listenerLock;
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
        builder.WebHost.PreferHostingUrls(false);
        builder.WebHost.ConfigureKestrel(options =>
        {
            // Discard environment-defined Kestrel endpoints. Only the code-defined Unix listener is allowed.
            options.Configure(new ConfigurationBuilder().Build());
            options.ListenUnixSocket(SshApiSocket.Path, listener =>
            {
                listener.Protocols = HttpProtocols.Http1;
                listener.Use(access.AcceptAsync);
            });
            options.Limits.MaxRequestBodySize = configuration.Security.MaxBodyBytes;
            options.Limits.MaxConcurrentConnections = 64;
            options.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
            options.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(30);
            options.AddServerHeader = false;
        });
        builder.WebHost.UseSockets(options => options.CreateBoundListenSocket = endpoint => SshApiSocket.Bind(endpoint, socketGroup));

        await using var app = builder.Build();
        var stateStore = new StateStore(configuration.Storage.Root);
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
        await using var lookingGlass = new BirdLookingGlass(
            configuration.Bird, app.Services.GetRequiredService<ILogger<BirdLookingGlass>>());
        lookingGlass.Start();
        var historyStore = new HistoryStore(configuration.Storage.Root);
        var auditLog = new AuditLog(configuration.Storage.Root);
        var auditSigner = configuration.AuditAnchor.Enabled
            ? new GpgService(new ExternalProcessRunner(), new GpgOptions
            {
                BinaryPath = configuration.Security.GpgBinary,
                HomeDirectory = Path.Combine(configuration.Storage.Root, configuration.Security.GpgHome),
                Timeout = TimeSpan.FromSeconds(30)
            })
            : null;
        await using var auditAnchorService = new AuditAnchorService(
            configuration,
            identity,
            auditLog,
            auditSigner,
            app.Services.GetRequiredService<ILogger<AuditAnchorService>>());
        auditAnchorService.Start();
        var diagnostics = new DiagnosticsService(configuration, stateStore, access);
        using var router = new ApiRouter(
            configuration,
            identity,
            stateStore,
            applyCoordinator,
            lookingGlass,
            historyStore,
            auditLog,
            app.Services.GetRequiredService<ILogger<ApiRouter>>(),
            access,
            diagnostics);

        var controlSocketPath = Path.Combine(configuration.Storage.RuntimeDirectory, "control.sock");
        var reloadGate = new object();
        await using var controlServer = new ControlSocketServer(
            controlSocketPath,
            new LocalControlHandler(applyCoordinator, stateStore, () =>
            {
                lock (reloadGate)
                {
                    var candidate = DaemonConfigLoader.LoadPrivileged(configPath);
                    access.Replace(candidate.SshAccess);
                    if (app.Logger.IsEnabled(LogLevel.Information))
                    {
                        var (principalCount, _) = access.GetCounts();
                        LogAccessReloaded(app.Logger, principalCount);
                    }

                    return new LocalControlResponse { Success = true, Message = "SSH access policy reloaded." };
                }
            }),
            app.Services.GetRequiredService<ILogger<ControlSocketServer>>());
        await controlServer.StartAsync(cancellationToken).ConfigureAwait(false);

        app.Run(router.HandleAsync);

        LogStarting(
            app.Logger,
            DaemonVersionInfo.Version,
            configuration.NodeName,
            SshApiSocket.Path);

        await app.StartAsync(cancellationToken).ConfigureAwait(false);
        await app.WaitForShutdownAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Logs the daemon startup context at information level.
    /// </summary>
    /// <param name="logger">The logger used to write the entry.</param>
    /// <param name="version">The daemon version.</param>
    /// <param name="nodeName">The node name.</param>
    /// <param name="path">The fixed API socket path.</param>
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Information,
        Message = "dn42-daemon {Version} starting for node {NodeName} on Unix socket {Path}")]
    private static partial void LogStarting(
        ILogger logger,
        string version,
        string nodeName,
        string path);

    /// <summary>
    /// Logs successful replacement of the live SSH access policy.
    /// </summary>
    /// <param name="logger">The daemon logger.</param>
    /// <param name="count">The number of authorized accounts in the replacement policy.</param>
    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "SSH access policy reloaded with {Count} principal(s)")]
    private static partial void LogAccessReloaded(ILogger logger, int count);
}
