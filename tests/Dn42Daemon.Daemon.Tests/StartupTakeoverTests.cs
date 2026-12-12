using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Apply;
using Dn42Daemon.Daemon.Bird;
using Microsoft.Extensions.Logging;
using System.Text;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>Exercises service startup and restart against committed state and a simulated host.</summary>
public sealed class StartupTakeoverTests
{
    /// <summary>Restores a cold node even when one WireGuard peer's hostname cannot be resolved.</summary>
    /// <returns>A task that verifies ordering, cleanup, logging and retry.</returns>
    [Fact]
    public async Task ColdBootSkipsFailedWireGuardAndStartsBirdAfterHealthyLinks()
    {
        using var node = new Node();
        node.SeedGeneration([Tunnel("bad-wg"), Tunnel("good-wg"), Tunnel("manual-wg", autoStart: false)]);
        node.Runner.DnsUnavailable = true;
        await using var coordinator = node.CreateCoordinator();
        var token = TestContext.Current.CancellationToken;

        await coordinator.InitializeAsync(token);

        Assert.Equal(
            ["add bad-wg", "setconf bad-wg", "delete bad-wg", "add good-wg", "setconf good-wg", "up good-wg", "start BIRD"],
            node.Runner.Changes);
        Assert.Equal(Node.BirdConfig, node.Runner.ConfigAtStart);
        var warning = Assert.Single(node.Logger.Warnings,
            message => message.Contains("bad-wg", StringComparison.Ordinal));
        Assert.Contains("bad-wg", warning, StringComparison.Ordinal);
        Assert.Contains("Unable to resolve a WireGuard peer endpoint", warning, StringComparison.Ordinal);
        Assert.DoesNotContain("fixture-key-material", warning, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(node.Root, "run", "tunnels")));

        node.Runner.DnsUnavailable = false;
        node.Runner.Changes.Clear();
        Assert.True(await coordinator.ReconcileAsync("reconciler", token));
        Assert.Equal(["add bad-wg", "setconf bad-wg", "up bad-wg"], node.Runner.Changes);
    }

    /// <summary>Repairs files and missing links on daemon restart without restarting a live BIRD or link.</summary>
    /// <returns>A task that verifies the warm restart only reloads repaired files after network recovery.</returns>
    [Fact]
    public async Task RestartKeepsRunningBirdAndHealthyWireGuard()
    {
        using var node = new Node();
        node.SeedGeneration([Tunnel("existing-wg"), Tunnel("missing-wg")]);
        node.Runner.Links.Add("existing-wg", true);
        node.Runner.BirdRunning = true;
        var token = TestContext.Current.CancellationToken;

        await using (var coordinator = node.CreateCoordinator())
        {
            await coordinator.InitializeAsync(token);
        }

        Assert.Equal(["add missing-wg", "setconf missing-wg", "up missing-wg", "reload BIRD"], node.Runner.Changes);
        Assert.Equal(Node.BirdConfig, await File.ReadAllTextAsync(node.ConfigPath, token));

        node.Runner.Changes.Clear();
        await using var restarted = node.CreateCoordinator();
        await restarted.InitializeAsync(token);
        Assert.Empty(node.Runner.Changes);
    }

    /// <summary>Retries a failed BIRD start even before any project has been applied.</summary>
    /// <returns>A task that verifies the initial start failure does not abort initialization.</returns>
    [Fact]
    public async Task FirstStartUsesExistingConfigAndCanRetryServiceFailure()
    {
        using var node = new Node();
        var token = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(node.ConfigPath, Node.BirdConfig, token);
        node.Runner.BirdStartFails = true;
        await using var coordinator = node.CreateCoordinator();

        await coordinator.InitializeAsync(token);
        Assert.False(node.Runner.BirdRunning);
        Assert.Contains("Could not start the BIRD service", Assert.Single(node.Logger.Warnings), StringComparison.Ordinal);

        node.Runner.BirdStartFails = false;
        await coordinator.ReconcileAsync("reconciler", token);
        Assert.True(node.Runner.BirdRunning);
        Assert.Equal(["start BIRD", "start BIRD"], node.Runner.Changes);
        Assert.Equal(Node.BirdConfig, node.Runner.ConfigAtStart);
    }

    /// <summary>Restores the prior BIRD files during cold recovery before starting the service.</summary>
    /// <returns>A task verifying recovery succeeds with BIRD initially stopped.</returns>
    [Fact]
    public async Task ColdBootRecoversInterruptedBirdWriteWithoutReloadingStoppedService()
    {
        using var node = new Node();
        var token = TestContext.Current.CancellationToken;
        var previous = node.SeedGeneration([Tunnel("recovered-wg")]);
        await File.WriteAllTextAsync(node.ConfigPath, "interrupted candidate", token);
        var journal = new ApplyRecoveryJournal(node.Root);
        journal.Save(new ApplyRecoveryRecord
        {
            OperationId = Guid.NewGuid().ToString("N"),
            Backend = "runtime-only",
            PreviousState = previous,
            PreviousBird = new Dictionary<string, byte[]> { ["bird.conf"] = Encoding.UTF8.GetBytes(Node.BirdConfig) }
        });
        await using var coordinator = node.CreateCoordinator();

        await coordinator.InitializeAsync(token);

        Assert.Null(journal.Read());
        Assert.Equal(["add recovered-wg", "setconf recovered-wg", "up recovered-wg", "start BIRD"], node.Runner.Changes);
        Assert.Equal(Node.BirdConfig, node.Runner.ConfigAtStart);
    }

    /// <summary>Defers both network changes and BIRD startup while durable recovery is unresolved.</summary>
    /// <returns>A task verifying startup and later background reconciliation leave the pending node untouched.</returns>
    [Fact]
    public async Task RecoveryRequiredDefersNetworkAndBirdStartup()
    {
        using var node = new Node();
        var previous = node.SeedGeneration([Tunnel("pending-wg")]);
        var journal = new ApplyRecoveryJournal(node.Root);
        journal.Save(new ApplyRecoveryRecord
        {
            OperationId = Guid.NewGuid().ToString("N"),
            Backend = "runtime-only",
            Phase = ApplyRecoveryPhase.RecoveryRequired,
            PreviousState = previous
        });
        await using var coordinator = node.CreateCoordinator();
        var token = TestContext.Current.CancellationToken;

        await coordinator.InitializeAsync(token);
        Assert.False(await coordinator.ReconcileAsync("reconciler", token));

        Assert.Empty(node.Runner.Changes);
        Assert.False(File.Exists(node.ConfigPath));
        Assert.Equal(ApplyRecoveryPhase.RecoveryRequired, journal.Read()?.Phase);
    }

    /// <summary>Leaves an externally managed BIRD service alone.</summary>
    /// <returns>A task that verifies opting out also skips service retries.</returns>
    [Fact]
    public async Task DisablingServiceManagementSkipsBirdStart()
    {
        using var node = new Node();
        await using var coordinator = node.CreateCoordinator(manageService: false);
        var token = TestContext.Current.CancellationToken;
        await coordinator.InitializeAsync(token);
        await coordinator.ReconcileAsync("reconciler", token);

        Assert.Empty(node.Runner.Changes);
    }

    /// <summary>Checks the service-manager commands on both supported init systems.</summary>
    /// <param name="useSystemd">Whether the node uses systemd or OpenRC.</param>
    /// <param name="statusCommand">The expected status command.</param>
    /// <param name="startCommand">The expected start command.</param>
    /// <returns>A task verifying both commands can run successfully.</returns>
    [Theory]
    [InlineData(true, "/usr/bin/systemctl is-active --quiet bird.service", "/usr/bin/systemctl start bird.service")]
    [InlineData(false, "/sbin/rc-service bird status", "/sbin/rc-service bird start")]
    public async Task RequestsTheDistributionService(bool useSystemd, string statusCommand, string startCommand)
    {
        using var node = new Node();
        var service = new BirdService(node.Runner, useSystemd);
        var token = TestContext.Current.CancellationToken;

        Assert.False(await service.IsRunningAsync(token));
        await service.StartAsync(token);
        Assert.Equal([statusCommand, startCommand], node.Runner.Commands);
    }

    /// <summary>Creates a desired WireGuard link for the committed generation.</summary>
    /// <param name="name">Name of the link.</param>
    /// <param name="autoStart">Whether the daemon should restore the link automatically.</param>
    /// <returns>The desired WireGuard configuration.</returns>
    private static TunnelDesired Tunnel(string name, bool autoStart = true)
    {
        return new TunnelDesired
        {
            Id = name,
            Name = name,
            Kind = TunnelKind.WireGuard,
            AutoStart = autoStart,
            DesiredState = DesiredPresence.Up,
            WireGuard = new WireGuardSettings
            {
                PrivateKeyRef = "fixture",
                Peers = [new WireGuardPeer { PublicKey = new string('A', 43) + "=", Endpoint = "peer.example:51820" }]
            }
        };
    }

    /// <summary>Owns the simulated node state and process runner.</summary>
    private sealed class Node : IDisposable
    {
        /// <summary>The contents of the generation's BIRD configuration.</summary>
        internal const string BirdConfig = "router id 192.0.2.1;";

        /// <summary>Initializes isolated state and BIRD directories.</summary>
        internal Node()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            Store = new StateStore(Root);
            Runner = new StartupRunner(ConfigPath);
        }

        /// <summary>Gets the private test directory.</summary>
        internal string Root { get; } = Directory.CreateTempSubdirectory("dn42-startup-").FullName;

        /// <summary>Gets the installed BIRD file path.</summary>
        internal string ConfigPath => Path.Combine(Root, "bird", "bird.conf");

        /// <summary>Gets the shared state store.</summary>
        internal StateStore Store { get; }

        /// <summary>Gets the shared simulated kernel and init system.</summary>
        internal StartupRunner Runner { get; }

        /// <summary>Gets the coordinator warning log.</summary>
        internal StartupLogger Logger { get; } = new();

        /// <summary>Writes committed state without configuring any live resources.</summary>
        /// <param name="tunnels">The saved list of desired tunnels.</param>
        /// <returns>The saved state.</returns>
        internal StateSnapshot SeedGeneration(List<TunnelDesired> tunnels)
        {
            const string GenerationId = "committed";
            var state = new StateSnapshot
            {
                NodeName = "startup",
                CurrentGeneration = 1,
                CurrentGenerationId = GenerationId,
                Resources = new DesiredResources { Tunnels = tunnels }
            };
            Store.PutSecret("fixture", new string('A', 43) + "=");
            Store.SaveGeneration(new GenerationRecord
            {
                Generation = 1,
                GenerationId = GenerationId,
                Actor = "admin",
                BirdConfHash = string.Empty
            }, new Dictionary<string, byte[]> { ["bird.conf"] = Encoding.UTF8.GetBytes(BirdConfig) });
            Store.SaveState(state);
            return state;
        }

        /// <summary>Creates a fresh coordinator sharing only the simulated host and durable state.</summary>
        /// <param name="manageService">Whether to take over starting BIRD.</param>
        /// <returns>The new coordinator.</returns>
        internal ApplyCoordinator CreateCoordinator(bool manageService = true)
        {
            var configuration = new DaemonConfiguration
            {
                NodeName = "startup",
                Bird = new BirdOptions
                {
                    Root = Path.GetDirectoryName(ConfigPath)!,
                    ConfigReadGroup = string.Empty,
                    ManageService = manageService
                },
                Network = new NetworkOptions { Backend = "runtime-only" },
                Storage = new StorageOptions { Root = Root, RuntimeDirectory = Path.Combine(Root, "run") }
            };
            var paths = new NetworkBackendPaths
            {
                IfupdownInterfacesDirectory = Path.Combine(Root, "ifupdown"),
                IfupdownIfUpDirectory = Path.Combine(Root, "if-up.d"),
                SystemdNetworkDirectory = Path.Combine(Root, "networkd"),
                NetplanDirectory = Path.Combine(Root, "netplan"),
                NetworkManagerConnectionDirectory = Path.Combine(Root, "networkmanager"),
                HookScriptPath = Path.Combine(Root, "network-persist.sh")
            };
            return new ApplyCoordinator(configuration, Store, Runner, new OperationManager(), Logger, networkPaths: paths);
        }

        /// <inheritdoc />
        public void Dispose()
        {
            Directory.Delete(Root, recursive: true);
        }
    }

    /// <summary>Records warnings, including exception diagnostics.</summary>
    private sealed class StartupLogger : ILogger<ApplyCoordinator>
    {
        /// <summary>Gets the captured warning messages.</summary>
        internal List<string> Warnings { get; } = [];

        /// <inheritdoc />
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return null;
        }

        /// <inheritdoc />
        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel == LogLevel.Warning;
        }

        /// <inheritdoc />
        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Warnings.Add(formatter(state, exception) + " " + exception?.Message);
            }
        }
    }

    /// <summary>Simulates live WireGuard links and the host service manager.</summary>
    /// <param name="configPath">Path read by BIRD when the service starts.</param>
    private sealed class StartupRunner(string configPath) : IProcessRunner
    {
        /// <summary>Gets the simulated links keyed by name with their administrative state.</summary>
        internal Dictionary<string, bool> Links { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the sequence of mutating actions.</summary>
        internal List<string> Changes { get; } = [];

        /// <summary>Gets the complete service-manager commands.</summary>
        internal List<string> Commands { get; } = [];

        /// <summary>Gets or sets whether the service is running.</summary>
        internal bool BirdRunning { get; set; }

        /// <summary>Gets or sets whether a service start request should fail.</summary>
        internal bool BirdStartFails { get; set; }

        /// <summary>Gets or sets whether the first peer's DNS is unavailable.</summary>
        internal bool DnsUnavailable { get; set; }

        /// <summary>Gets the configuration BIRD read on the last successful start.</summary>
        internal string? ConfigAtStart { get; private set; }

        /// <inheritdoc />
        public Task<ProcessResult> RunAsync(
            string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, string? workingDirectory,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = Run(fileName, arguments);
            return Task.FromResult(result);
        }

        /// <summary>Runs a simulated host command.</summary>
        /// <param name="fileName">The external command executable.</param>
        /// <param name="arguments">The command arguments.</param>
        /// <returns>The simulated exit code and output.</returns>
        /// <exception cref="InvalidOperationException">An unexpected command was issued.</exception>
        private ProcessResult Run(string fileName, IReadOnlyList<string> arguments)
        {
            if (fileName is "/usr/bin/systemctl" or "/sbin/rc-service")
            {
                Commands.Add(fileName + " " + string.Join(' ', arguments));
            }

            switch (arguments)
            {
                case ["-j", "-d", "link", "show", "dev", var name]:
                    if (!Links.TryGetValue(name, out var up))
                    {
                        return new ProcessResult { ExitCode = 1 };
                    }

                    var flags = up ? """["UP"]""" : "[]";
                    return new ProcessResult
                    {
                        StandardOutput = $$$"""[{"ifname":"{{{name}}}","flags":{{{flags}}},"linkinfo":{"info_kind":"wireguard"}}]"""
                    };
                case ["-j", "addr", "show", "dev", _]:
                    return new ProcessResult { StandardOutput = "[]" };
                case ["show", _, "dump"]:
                    return new ProcessResult { StandardOutput = "(none)\tkey\t51820\toff\n" };
                case ["link", "add", "dev", var name, "type", "wireguard"]:
                    Changes.Add("add " + name);
                    Links.Add(name, false);
                    break;
                case [("setconf" or "syncconf") and var verb, var name, _]:
                    Changes.Add(verb + " " + name);
                    if (name == "bad-wg" && DnsUnavailable)
                    {
                        return new ProcessResult { ExitCode = 1, StandardError = "Name or service not known: fixture-key-material" };
                    }

                    break;
                case ["link", "set", "dev", var name, "up"]:
                    Changes.Add("up " + name);
                    Links[name] = true;
                    break;
                case ["link", "del", "dev", var name]:
                    Changes.Add("delete " + name);
                    Links.Remove(name);
                    break;
                case ["is-active", "--quiet", "bird.service"] or ["bird", "status"]:
                    return new ProcessResult { ExitCode = BirdRunning ? 0 : 3 };
                case ["start", "bird.service"] or ["bird", "start"]:
                    Changes.Add("start BIRD");
                    if (BirdStartFails)
                    {
                        return new ProcessResult { ExitCode = 1 };
                    }

                    BirdRunning = true;
                    ConfigAtStart = File.Exists(configPath) ? File.ReadAllText(configPath) : null;
                    break;
                case [.., "configure"]:
                    Changes.Add("reload BIRD");
                    return new ProcessResult { ExitCode = BirdRunning ? 0 : 1 };
                default:
                    throw new InvalidOperationException("Unexpected command " + fileName + " " + string.Join(' ', arguments));
            }

            return new ProcessResult();
        }
    }
}
