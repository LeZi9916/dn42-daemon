using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Apply;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>
/// Contains tests for the startup persistence refresh and backend switch behavior.
/// </summary>
public sealed class ApplyCoordinatorBackendTests
{
    /// <summary>
    /// Rewrites the current state through the selected native backend on startup.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task InitializeRefreshesNativeBackendFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var paths = CreatePaths(root);
            var configuration = CreateConfiguration(root, "systemd-networkd");
            var store = new StateStore(root);
            store.SaveState(new StateSnapshot
            {
                NodeName = "cn1",
                CurrentGeneration = 1,
                CurrentGenerationId = "gen-1",
                Resources = new DesiredResources
                {
                    Interfaces =
                    [
                        new InterfaceDesired
                        {
                            Id = "dummy0",
                            Name = "dummy0",
                            Kind = InterfaceKind.Dummy,
                            DesiredState = DesiredPresence.Up,
                            AutoStart = true,
                            Mtu = 1420,
                            Addresses = [new InterfaceAddress { Cidr = "10.100.0.1/32" }]
                        }
                    ]
                }
            });

            await using var coordinator = new ApplyCoordinator(
                configuration,
                store,
                new NoopProcessRunner(),
                new OperationManager(),
                NullLogger<ApplyCoordinator>.Instance,
                networkPaths: paths);
            await coordinator.InitializeAsync(TestContext.Current.CancellationToken);

            Assert.True(File.Exists(Path.Combine(paths.SystemdNetworkDirectory, "10-dn42-dummy0.netdev")));
            Assert.True(File.Exists(Path.Combine(paths.SystemdNetworkDirectory, "10-dn42-dummy0.network")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Removes files from an inactive backend after a successful startup refresh.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task InitializeCleansInactiveBackendFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var paths = CreatePaths(root);
            Directory.CreateDirectory(paths.NetplanDirectory);
            var inactive = Path.Combine(paths.NetplanDirectory, "90-dn42-old.yaml");
            File.WriteAllText(inactive, "# Managed by dn42-daemon\nnetwork:\n  version: 2\n");
            var configuration = CreateConfiguration(root, "systemd-networkd");
            var store = new StateStore(root);
            store.SaveState(new StateSnapshot
            {
                NodeName = "cn1",
                CurrentGeneration = 1,
                CurrentGenerationId = "gen-1"
            });

            await using var coordinator = new ApplyCoordinator(
                configuration,
                store,
                new NoopProcessRunner(),
                new OperationManager(),
                NullLogger<ApplyCoordinator>.Instance,
                networkPaths: paths);
            await coordinator.InitializeAsync(TestContext.Current.CancellationToken);

            Assert.False(File.Exists(inactive));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Creates a minimal daemon configuration for the native backend.
    /// </summary>
    /// <param name="root">Temporary storage root.</param>
    /// <param name="backend">Backend name.</param>
    /// <returns>The configuration.</returns>
    private static DaemonConfiguration CreateConfiguration(string root, string backend)
    {
        return new DaemonConfiguration
        {
            NodeName = "cn1",
            Storage = new StorageOptions
            {
                Root = root,
                RuntimeDirectory = Path.Combine(root, "run")
            },
            Bird = new BirdOptions
            {
                Enabled = false,
                Root = Path.Combine(root, "bird")
            },
            Network = new NetworkOptions
            {
                Backend = backend,
                InterfacesDirectory = Path.Combine(root, "interfaces.d")
            }
        };
    }

    /// <summary>
    /// Creates backend paths rooted in the temporary directory.
    /// </summary>
    /// <param name="root">Temporary root.</param>
    /// <returns>The backend paths.</returns>
    private static NetworkBackendPaths CreatePaths(string root)
    {
        return new NetworkBackendPaths
        {
            IfupdownInterfacesDirectory = Path.Combine(root, "interfaces.d"),
            IfupdownInterfacesFile = Path.Combine(root, "interfaces"),
            IfupdownIfUpDirectory = Path.Combine(root, "if-up.d"),
            SystemdNetworkDirectory = Path.Combine(root, "systemd-network"),
            NetplanDirectory = Path.Combine(root, "netplan"),
            NetworkManagerConnectionDirectory = Path.Combine(root, "system-connections"),
            NetworkManagerDispatcherDirectory = Path.Combine(root, "dispatcher.d"),
            NetworkManagerDispatcherScriptPath = Path.Combine(root, "dispatcher.d", "90-dn42-daemon"),
            HookScriptPath = Path.Combine(root, "hooks", "network-persist.sh"),
            HookUnitPath = Path.Combine(root, "systemd", "dn42-daemon-network-persist.service")
        };
    }

    /// <summary>
    /// Creates a temporary directory.
    /// </summary>
    /// <returns>The directory path.</returns>
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "dn42-apply-backend-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// A process runner that returns success without executing anything.
    /// </summary>
    private sealed class NoopProcessRunner : IProcessRunner
    {
        /// <inheritdoc />
        public Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new ProcessResult { ExitCode = 0 });
        }
    }
}
