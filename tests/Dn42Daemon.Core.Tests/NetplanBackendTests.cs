using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking.Persistence;
using System.ComponentModel;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for the netplan persistence backend.
/// </summary>
public sealed class NetplanBackendTests
{
    /// <summary>
    /// Generates a dummy-devices YAML fragment and validates it with netplan.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task GeneratesYamlAndValidatesWithNetplan()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner();
        var backend = new NetplanBackend(runner, environment.NetplanOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32", "fd00::1/128")],
            PersistenceApplyContext.Default);

        var path = Path.Combine(environment.Paths.NetplanDirectory, "90-dn42-dummy0.yaml");
        Assert.True(File.Exists(path));
        Assert.Equal(
            NetworkBackendTestEnvironment.Normalize(
                """
                # Managed by dn42-daemon
                network:
                  version: 2
                  renderer: networkd
                  dummy-devices:
                    dummy0:
                      dhcp4: false
                      dhcp6: false
                      optional: true
                      mtu: 1420
                      addresses:
                        - "10.100.0.1/32"
                        - "fd00::1/128"

                """),
            NetworkBackendTestEnvironment.Normalize(File.ReadAllText(path)));

        var call = Assert.Single(runner.CallsFor("netplan"));
        Assert.Equal("generate", call.Arguments[0]);
        Assert.Equal("--root-dir", call.Arguments[1]);
        Assert.True(Path.IsPathRooted(call.Arguments[2]));
        Assert.Contains(path, result.WrittenFiles);
        Assert.True(result.BootActivationConfigured);

        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(path));
        }
    }

    /// <summary>
    /// Writes activation-mode manual for non-autostarted and down interfaces.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task WritesActivationModeForManualAndDown()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new NetplanBackend(
            new IfupdownScriptedProcessRunner(),
            new NetplanOptions
            {
                NetplanDirectory = environment.Paths.NetplanDirectory,
                FilePrefix = environment.Paths.NetplanFilePrefix,
                Hook = environment.HookOptions,
                ValidateWithNetplan = false
            });
        var up = NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32");
        var manual = new InterfaceDesired
        {
            Id = up.Id,
            Name = up.Name,
            Kind = up.Kind,
            DesiredState = up.DesiredState,
            AutoStart = false,
            Mtu = up.Mtu,
            Addresses = up.Addresses
        };
        var down = new InterfaceDesired
        {
            Id = "dummy1",
            Name = "dummy1",
            Kind = InterfaceKind.Dummy,
            DesiredState = DesiredPresence.Down,
            AutoStart = true,
            Mtu = 1400,
            Addresses = [new InterfaceAddress { Cidr = "10.100.0.2/32" }]
        };

        await backend.ApplyAsync([manual, down], PersistenceApplyContext.Default);

        var manualPath = Path.Combine(environment.Paths.NetplanDirectory, "90-dn42-dummy0.yaml");
        var downPath = Path.Combine(environment.Paths.NetplanDirectory, "90-dn42-dummy1.yaml");
        Assert.Contains(
            "activation-mode: manual",
            NetworkBackendTestEnvironment.Normalize(File.ReadAllText(manualPath)),
            StringComparison.Ordinal);
        Assert.Contains(
            "activation-mode: manual",
            NetworkBackendTestEnvironment.Normalize(File.ReadAllText(downPath)),
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "activation-mode: off",
            NetworkBackendTestEnvironment.Normalize(File.ReadAllText(downPath)),
            StringComparison.Ordinal);
    }

    /// <summary>
    /// Generates the shared physical hook for a physical interface.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task GeneratesHookForPhysicalInterface()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new NetplanBackend(
            new IfupdownScriptedProcessRunner(),
            environment.NetplanOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Physical("eth0", 1500, "10.100.0.1/32")],
            PersistenceApplyContext.Default);

        Assert.True(File.Exists(environment.Paths.HookScriptPath));
        Assert.False(Directory.Exists(environment.Paths.NetplanDirectory));
        Assert.Contains(environment.Paths.HookScriptPath, result.WrittenFiles);
    }

    /// <summary>
    /// Does not write YAML when netplan rejects the generated configuration.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DoesNotWriteWhenNetplanValidationFails()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner(call =>
            call.FileName == "netplan"
                ? IfupdownScriptedProcessRunner.Error("invalid configuration")
                : IfupdownScriptedProcessRunner.Ok());
        var backend = new NetplanBackend(runner, environment.NetplanOptions);

        await Assert.ThrowsAsync<NetworkPersistenceException>(
            () => backend.ApplyAsync(
                [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
                PersistenceApplyContext.Default));

        Assert.False(File.Exists(Path.Combine(environment.Paths.NetplanDirectory, "90-dn42-dummy0.yaml")));
    }

    /// <summary>
    /// Skips netplan validation with a warning when netplan is unavailable.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task SkipsNetplanValidationWhenToolIsUnavailable()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner(call =>
            call.FileName == "netplan"
                ? throw new Win32Exception(2, "The system cannot find the file specified.")
                : IfupdownScriptedProcessRunner.Ok());
        var backend = new NetplanBackend(runner, environment.NetplanOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
            PersistenceApplyContext.Default);

        Assert.True(File.Exists(Path.Combine(environment.Paths.NetplanDirectory, "90-dn42-dummy0.yaml")));
        Assert.Contains(result.Warnings, warning => warning.Contains("not available", StringComparison.Ordinal));
    }

    /// <summary>
    /// Dry-run does not create a temporary validation root or write YAML.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DryRunDoesNotWriteOrValidate()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner();
        var backend = new NetplanBackend(runner, environment.NetplanOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
            new PersistenceApplyContext { DryRun = true });

        Assert.True(result.Changed);
        Assert.False(Directory.Exists(environment.Paths.NetplanDirectory));
        Assert.Empty(runner.Calls);
    }

    /// <summary>
    /// Rollback restores the previous YAML content.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RollbackRestoresPreviousYaml()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new NetplanBackend(
            new IfupdownScriptedProcessRunner(),
            new NetplanOptions
            {
                NetplanDirectory = environment.Paths.NetplanDirectory,
                FilePrefix = environment.Paths.NetplanFilePrefix,
                Hook = environment.HookOptions,
                ValidateWithNetplan = false
            });
        await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
            PersistenceApplyContext.Default);
        var path = Path.Combine(environment.Paths.NetplanDirectory, "90-dn42-dummy0.yaml");
        var previous = File.ReadAllText(path);

        var second = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1400, "10.100.0.2/32")],
            PersistenceApplyContext.Default);
        var rollback = await backend.RollbackAsync(second.Snapshot);

        Assert.True(rollback.Succeeded);
        Assert.Equal(previous, File.ReadAllText(path));
    }

    /// <summary>
    /// Rejects duplicate interface names.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RejectsDuplicateInterfaceNames()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new NetplanBackend(
            new IfupdownScriptedProcessRunner(),
            new NetplanOptions
            {
                NetplanDirectory = environment.Paths.NetplanDirectory,
                Hook = environment.HookOptions,
                ValidateWithNetplan = false
            });

        await Assert.ThrowsAsync<NetworkPersistenceException>(
            () => backend.ApplyAsync(
                [
                    NetworkBackendTestEnvironment.Dummy("dummy0", null, "10.0.0.1/32"),
                    NetworkBackendTestEnvironment.Dummy("dummy0", null, "10.0.0.2/32")
                ],
                PersistenceApplyContext.Default));
    }
}
