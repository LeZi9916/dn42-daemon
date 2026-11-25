using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking.Persistence;
using System.ComponentModel;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for the systemd-networkd persistence backend.
/// </summary>
public sealed class SystemdNetworkdBackendTests
{
    /// <summary>
    /// Generates a netdev and network file for an owned virtual interface.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task GeneratesNetdevAndNetworkForVirtualInterface()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new SystemdNetworkdBackend(
            new IfupdownScriptedProcessRunner(),
            environment.SystemdOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32", "fd00::1/128")],
            PersistenceApplyContext.Default);

        var netdevPath = Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-dummy0.netdev");
        var networkPath = Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-dummy0.network");
        Assert.True(File.Exists(netdevPath));
        Assert.True(File.Exists(networkPath));
        Assert.Equal(
            NetworkBackendTestEnvironment.Normalize(
                """
                # Managed by dn42-daemon
                [NetDev]
                Name=dummy0
                Kind=dummy
                MTUBytes=1420

                """),
            NetworkBackendTestEnvironment.Normalize(File.ReadAllText(netdevPath)));
        Assert.Equal(
            NetworkBackendTestEnvironment.Normalize(
                """
                # Managed by dn42-daemon
                [Match]
                Name=dummy0

                [Link]
                ActivationPolicy=up
                RequiredForOnline=no

                [Network]
                DHCP=no
                ConfigureWithoutCarrier=yes
                Address=10.100.0.1/32
                Address=fd00::1/128

                """),
            NetworkBackendTestEnvironment.Normalize(File.ReadAllText(networkPath)));
        Assert.Contains(netdevPath, result.WrittenFiles);
        Assert.Contains(networkPath, result.WrittenFiles);
        Assert.True(result.BootActivationConfigured);
        Assert.False(result.FallbackRequired);
        Assert.False(File.Exists(environment.Paths.HookScriptPath));

        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
                File.GetUnixFileMode(netdevPath));
        }
    }

    /// <summary>
    /// Writes a manual-activation network file when autostart is disabled.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task WritesManualNetworkWhenAutoStartDisabled()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new SystemdNetworkdBackend(
            new IfupdownScriptedProcessRunner(),
            environment.SystemdOptions);
        var desired = NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32");
        var withoutAuto = new InterfaceDesired
        {
            Id = desired.Id,
            Name = desired.Name,
            Kind = desired.Kind,
            DesiredState = desired.DesiredState,
            AutoStart = false,
            Mtu = desired.Mtu,
            Addresses = desired.Addresses
        };

        await backend.ApplyAsync([withoutAuto], PersistenceApplyContext.Default);

        var networkPath = Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-dummy0.network");
        var content = NetworkBackendTestEnvironment.Normalize(File.ReadAllText(networkPath));
        Assert.Contains("ActivationPolicy=manual", content, StringComparison.Ordinal);
        Assert.Contains("Address=10.100.0.1/32", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Unmanaged=yes", content, StringComparison.Ordinal);
    }

    /// <summary>
    /// Writes the down activation policy for a virtual interface that should stay down.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task WritesDownActivationPolicy()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new SystemdNetworkdBackend(
            new IfupdownScriptedProcessRunner(),
            environment.SystemdOptions);
        var desired = NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32");
        var down = new InterfaceDesired
        {
            Id = desired.Id,
            Name = desired.Name,
            Kind = desired.Kind,
            DesiredState = DesiredPresence.Down,
            AutoStart = true,
            Mtu = desired.Mtu,
            Addresses = desired.Addresses
        };

        await backend.ApplyAsync([down], PersistenceApplyContext.Default);

        var networkPath = Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-dummy0.network");
        Assert.Contains(
            "ActivationPolicy=down",
            NetworkBackendTestEnvironment.Normalize(File.ReadAllText(networkPath)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Generates a hook for physical interfaces without writing a networkd network file.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task GeneratesHookForPhysicalInterfaces()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new SystemdNetworkdBackend(
            new IfupdownScriptedProcessRunner(),
            environment.SystemdOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Physical("eth0", 1500, "10.100.0.1/32")],
            PersistenceApplyContext.Default);

        Assert.True(File.Exists(environment.Paths.HookScriptPath));
        Assert.False(File.Exists(Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-eth0.network")));
        var content = NetworkBackendTestEnvironment.Normalize(File.ReadAllText(environment.Paths.HookScriptPath));
        Assert.Contains("ip link set dev \"$1\" mtu 1500", content, StringComparison.Ordinal);
        Assert.Contains("ip addr replace 10.100.0.1/32 dev \"$1\"", content, StringComparison.Ordinal);
        Assert.Contains(environment.Paths.HookScriptPath, result.WrittenFiles);

        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute,
                File.GetUnixFileMode(environment.Paths.HookScriptPath));
        }
    }

    /// <summary>
    /// Refuses to overwrite a target that is not managed by the daemon.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RefusesToOverwriteUnmanagedFile()
    {
        using var environment = new NetworkBackendTestEnvironment();
        Directory.CreateDirectory(environment.Paths.SystemdNetworkDirectory);
        var path = Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-dummy0.network");
        File.WriteAllText(path, "[Match]\nName=dummy0\n");
        var backend = new SystemdNetworkdBackend(
            new IfupdownScriptedProcessRunner(),
            environment.SystemdOptions);

        await Assert.ThrowsAsync<NetworkPersistenceException>(
            () => backend.ApplyAsync(
                [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
                PersistenceApplyContext.Default));
        Assert.Equal("[Match]\nName=dummy0\n", File.ReadAllText(path));
    }

    /// <summary>
    /// Removes stale managed files and keeps unmanaged files with a warning.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RemovesStaleManagedFilesOnly()
    {
        using var environment = new NetworkBackendTestEnvironment();
        Directory.CreateDirectory(environment.Paths.SystemdNetworkDirectory);
        var managed = Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-old.network");
        var unmanaged = Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-keep.network");
        File.WriteAllText(managed, "# Managed by dn42-daemon\n[Match]\nName=old\n");
        File.WriteAllText(unmanaged, "[Match]\nName=keep\n");
        var backend = new SystemdNetworkdBackend(
            new IfupdownScriptedProcessRunner(),
            environment.SystemdOptions);

        var result = await backend.ApplyAsync([], PersistenceApplyContext.Default);

        Assert.False(File.Exists(managed));
        Assert.True(File.Exists(unmanaged));
        Assert.Contains(managed, result.RemovedFiles);
        Assert.Contains(result.Warnings, warning => warning.Contains("unmanaged", StringComparison.Ordinal));
    }

    /// <summary>
    /// Rollback restores previous content and removes newly created files.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RollbackRestoresPreviousContent()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new SystemdNetworkdBackend(
            new IfupdownScriptedProcessRunner(),
            environment.SystemdOptions);
        var first = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
            PersistenceApplyContext.Default);
        var networkPath = Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-dummy0.network");
        var previous = File.ReadAllText(networkPath);

        var second = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1400, "10.100.0.2/32")],
            PersistenceApplyContext.Default);
        Assert.NotEqual(previous, File.ReadAllText(networkPath));

        var rollback = await backend.RollbackAsync(second.Snapshot);

        Assert.True(rollback.Succeeded);
        Assert.Equal(previous, File.ReadAllText(networkPath));
        Assert.NotEmpty(first.WrittenFiles);
    }

    /// <summary>
    /// Dry-run plans files without writing or invoking validation commands.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DryRunDoesNotWriteOrInvokeRunner()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner();
        var backend = new SystemdNetworkdBackend(runner, environment.SystemdOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Physical("eth0", 1500, "10.100.0.1/32")],
            new PersistenceApplyContext { DryRun = true });

        Assert.True(result.Changed);
        Assert.Contains(environment.Paths.HookScriptPath, result.WrittenFiles);
        Assert.False(Directory.Exists(environment.Paths.SystemdNetworkDirectory));
        Assert.False(File.Exists(environment.Paths.HookScriptPath));
        Assert.Empty(runner.Calls);
    }

    /// <summary>
    /// Does not write files when hook shell validation fails.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DoesNotWriteWhenHookValidationFails()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner(call =>
            call.FileName == "sh" && call.Arguments.Contains("-n")
                ? IfupdownScriptedProcessRunner.Error("syntax error")
                : IfupdownScriptedProcessRunner.Ok());
        var backend = new SystemdNetworkdBackend(runner, environment.SystemdOptions);

        await Assert.ThrowsAsync<NetworkPersistenceException>(
            () => backend.ApplyAsync(
                [NetworkBackendTestEnvironment.Physical("eth0", 1500, "10.100.0.1/32")],
                PersistenceApplyContext.Default));

        Assert.False(File.Exists(environment.Paths.HookScriptPath));
    }

    /// <summary>
    /// Reports a boot fallback when the static hook unit is missing.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ReportsFallbackWhenHookUnitIsMissing()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var options = new SystemdNetworkdOptions
        {
            NetworkDirectory = environment.Paths.SystemdNetworkDirectory,
            FilePrefix = environment.Paths.SystemdFilePrefix,
            Hook = new NetworkHookOptions
            {
                ScriptPath = environment.Paths.HookScriptPath,
                UnitPath = environment.Paths.HookUnitPath,
                RequireUnit = true
            }
        };
        var backend = new SystemdNetworkdBackend(new IfupdownScriptedProcessRunner(), options);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Physical("eth0", 1500, "10.100.0.1/32")],
            PersistenceApplyContext.Default);

        Assert.True(result.FallbackRequired);
        Assert.Contains(result.Warnings, warning => warning.Contains("dn42-daemon-network-persist.service", StringComparison.Ordinal));
    }

    /// <summary>
    /// Skips shell validation with a warning when the shell is unavailable.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task SkipsShellValidationWhenShellIsUnavailable()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner(call =>
            call.FileName == "sh"
                ? throw new Win32Exception(2, "The system cannot find the file specified.")
                : IfupdownScriptedProcessRunner.Ok());
        var backend = new SystemdNetworkdBackend(runner, environment.SystemdOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Physical("eth0", 1500, "10.100.0.1/32")],
            PersistenceApplyContext.Default);

        Assert.True(File.Exists(environment.Paths.HookScriptPath));
        Assert.Contains(result.Warnings, warning => warning.Contains("not available", StringComparison.Ordinal));
    }

    /// <summary>
    /// Rejects invalid interface names before writing files.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsInvalidInterfaceName()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new SystemdNetworkdBackend(
            new IfupdownScriptedProcessRunner(),
            environment.SystemdOptions);
        var desired = NetworkBackendTestEnvironment.Dummy("bad/name", null);

        await Assert.ThrowsAsync<NetworkPersistenceException>(
            () => backend.ApplyAsync([desired], PersistenceApplyContext.Default));
    }
}
