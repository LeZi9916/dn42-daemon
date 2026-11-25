using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Core.Networking.Persistence;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Admin;
using Dn42Daemon.Security.Trust;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>
/// Contains unit tests for diagnostics service.
/// </summary>
public sealed class DiagnosticsServiceTests
{
    /// <summary>
    /// Reports storage bird and backend checks.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ReportsStorageBirdAndBackendChecks()
    {
        var root = CreateTempDirectory();
        try
        {
            var configuration = CreateConfiguration(root, birdEnabled: false);
            var store = new StateStore(root);
            var service = new DiagnosticsService(configuration, store, null, CreatePaths(root));

            var response = await service.RunAsync(TestContext.Current.CancellationToken);

            Assert.NotEmpty(response.Checks);
            Assert.Equal(ContractVersion, response.DaemonVersion);

            var storage = Check(response, "storage.root");
            Assert.Equal(DiagnosticStatus.Ok, storage.Status);

            var bird = Check(response, "bird.root");
            Assert.Equal(DiagnosticStatus.Warning, bird.Status);
            Assert.Contains("bird.enabled=false", bird.Detail, StringComparison.Ordinal);

            var trust = Check(response, "security.trust");
            Assert.Equal(DiagnosticStatus.Error, trust.Status);

            var state = Check(response, "state.applied");
            Assert.Equal(DiagnosticStatus.Warning, state.Status);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Reports trust entries and applied state.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ReportsTrustEntriesAndAppliedState()
    {
        var root = CreateTempDirectory();
        try
        {
            var configuration = CreateConfiguration(root, birdEnabled: false);
            var store = new StateStore(root);
            store.SaveState(new StateSnapshot
            {
                NodeName = "cn1",
                CurrentGeneration = 3,
                CurrentGenerationId = "gen-3"
            });

            using var trust = new TrustStore(Path.Combine(root, "trusted"));
            await trust.LoadAsync(TestContext.Current.CancellationToken);
            await trust.AddAsync(
                new TrustEntry
                {
                    Name = "admin",
                    Method = AuthenticationMethod.OpenPgp,
                    Identity = "pgp:0123456789ABCDEF0123456789ABCDEF01234567",
                    Role = TrustRole.Admin,
                    Fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567",
                    AddedAt = DateTimeOffset.UnixEpoch
                },
                null,
                TestContext.Current.CancellationToken);

            var service = new DiagnosticsService(configuration, store, trust, CreatePaths(root));
            var response = await service.RunAsync(TestContext.Current.CancellationToken);

            var trustCheck = Check(response, "security.trust");
            Assert.Equal(DiagnosticStatus.Ok, trustCheck.Status);
            Assert.Contains("管理员 1", trustCheck.Detail, StringComparison.Ordinal);

            var stateCheck = Check(response, "state.applied");
            Assert.Equal(DiagnosticStatus.Ok, stateCheck.Status);
            Assert.Contains("代次 3", stateCheck.Detail, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Config projection omits audit anchor bearer token.
    /// </summary>
    [Fact]
    public void ConfigProjectionOmitsAuditAnchorBearerToken()
    {
        var configuration = new DaemonConfiguration
        {
            NodeName = "cn1",
            AuditAnchor = new AuditAnchorOptions
            {
                Enabled = true,
                Endpoint = "https://anchor.example/v1/audit-anchor",
                BearerToken = "super-secret-token"
            }
        };

        var view = DaemonConfigProjection.Create(configuration);

        Assert.Equal("cn1", view.NodeName);
        Assert.True(view.AuditAnchorEnabled);
        Assert.Equal("https://anchor.example/v1/audit-anchor", view.AuditAnchorEndpoint);
        var json = System.Text.Json.JsonSerializer.Serialize(
            view,
            Dn42Daemon.Contracts.Json.Dn42JsonContext.Default.DaemonConfigView);
        Assert.DoesNotContain("super-secret-token", json, StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports backend-specific directories and helper files for the native backends.
    /// </summary>
    /// <param name="backend">Backend name.</param>
    /// <param name="checkId">Backend-specific directory check id.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Theory]
    [InlineData("systemd-networkd", "network.systemdNetwork")]
    [InlineData("netplan", "network.netplan")]
    [InlineData("networkmanager", "network.connections")]
    public async Task ReportsNativeBackendChecks(string backend, string checkId)
    {
        var root = CreateTempDirectory();
        try
        {
            var configuration = CreateConfiguration(root, birdEnabled: false, backend);
            var paths = CreatePaths(root);
            Directory.CreateDirectory(paths.SystemdNetworkDirectory);
            Directory.CreateDirectory(paths.NetplanDirectory);
            Directory.CreateDirectory(paths.NetworkManagerConnectionDirectory);
            Directory.CreateDirectory(Path.GetDirectoryName(paths.HookUnitPath)!);
            File.WriteAllText(paths.HookUnitPath, "[Unit]\nDescription=test\n");
            var store = new StateStore(root);
            var service = new DiagnosticsService(configuration, store, null, paths);

            var response = await service.RunAsync(TestContext.Current.CancellationToken);

            Assert.Equal(DiagnosticStatus.Ok, Check(response, "network.backend").Status);
            Assert.Equal(DiagnosticStatus.Ok, Check(response, checkId).Status);
            Assert.Equal(DiagnosticStatus.Ok, Check(response, "network.hookUnit").Status);
            Assert.Equal(DiagnosticStatus.Ok, Check(response, "network.inactiveFiles").Status);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Warns about managed files left behind by an inactive backend.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ReportsInactiveBackendFiles()
    {
        var root = CreateTempDirectory();
        try
        {
            var configuration = CreateConfiguration(root, birdEnabled: false, "ifupdown");
            var paths = CreatePaths(root);
            Directory.CreateDirectory(paths.NetplanDirectory);
            File.WriteAllText(
                Path.Combine(paths.NetplanDirectory, "90-dn42-old.yaml"),
                "# Managed by dn42-daemon\nnetwork:\n  version: 2\n");
            var store = new StateStore(root);
            var service = new DiagnosticsService(configuration, store, null, paths);

            var response = await service.RunAsync(TestContext.Current.CancellationToken);

            var inactive = Check(response, "network.inactiveFiles");
            Assert.Equal(DiagnosticStatus.Warning, inactive.Status);
            Assert.Contains("90-dn42-old.yaml", inactive.Detail, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Performs check.
    /// </summary>
    /// <param name="response">The response.</param>
    /// <param name="id">The id.</param>
    /// <returns>The computed result.</returns>
    private static DiagnosticCheck Check(DiagnosticsResponse response, string id)
    {
        return Assert.Single(response.Checks, check => string.Equals(check.Id, id, StringComparison.Ordinal));
    }

    /// <summary>
    /// Creates configuration.
    /// </summary>
    /// <param name="root">The root.</param>
    /// <param name="birdEnabled">The bird enabled.</param>
    /// <param name="backend">The network backend.</param>
    /// <returns>The computed result.</returns>
    private static DaemonConfiguration CreateConfiguration(
        string root,
        bool birdEnabled,
        string backend = "runtime-only")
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
                Enabled = birdEnabled,
                Binary = "/usr/sbin/bird",
                Ctl = "/usr/sbin/birdc",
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
    /// Creates backend paths rooted in a temporary directory.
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
    /// Gets the contract version.
    /// </summary>
    private static string ContractVersion => Dn42Daemon.Daemon.Versioning.DaemonVersionInfo.Version;

    /// <summary>
    /// Creates temp directory.
    /// </summary>
    /// <returns>The resulting string.</returns>
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
