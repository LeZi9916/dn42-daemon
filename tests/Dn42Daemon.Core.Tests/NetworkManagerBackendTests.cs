using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking.Persistence;
using System.ComponentModel;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for the NetworkManager persistence backend.
/// </summary>
public sealed class NetworkManagerBackendTests
{
    /// <summary>
    /// Generates a keyfile with a stable UUID and reloads NetworkManager profiles.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task GeneratesKeyfileWithStableUuidAndReloadsProfiles()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner();
        var backend = new NetworkManagerBackend(runner, environment.NetworkManagerOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32", "fd00::1/128")],
            PersistenceApplyContext.Default);

        var path = Path.Combine(environment.Paths.NetworkManagerConnectionDirectory, "dn42-dummy0.nmconnection");
        Assert.True(File.Exists(path));
        var content = NetworkBackendTestEnvironment.Normalize(File.ReadAllText(path));
        Assert.StartsWith("# Managed by dn42-daemon\n[connection]\n", content, StringComparison.Ordinal);
        Assert.Contains("id=dn42-dummy0\n", content, StringComparison.Ordinal);
        Assert.Contains("type=dummy\n", content, StringComparison.Ordinal);
        Assert.Contains("interface-name=dummy0\n", content, StringComparison.Ordinal);
        Assert.Contains("autoconnect=true\n", content, StringComparison.Ordinal);
        Assert.Contains("[ipv4]\nmethod=manual\naddress1=10.100.0.1/32\n", content, StringComparison.Ordinal);
        Assert.Contains("[ipv6]\nmethod=manual\naddress1=fd00::1/128\n", content, StringComparison.Ordinal);
        Assert.Contains("[dummy]\n", content, StringComparison.Ordinal);

        var uuidLine = content.Split('\n').Single(static line => line.StartsWith("uuid=", StringComparison.Ordinal));
        Assert.True(Guid.TryParse(uuidLine["uuid=".Length..], out var uuid));

        var reload = Assert.Single(runner.CallsFor("nmcli"));
        Assert.Equal(["connection", "reload"], reload.Arguments);
        Assert.Contains(path, result.WrittenFiles);
        Assert.True(result.BootActivationConfigured);

        var second = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32", "fd00::1/128")],
            PersistenceApplyContext.Default);
        var secondContent = NetworkBackendTestEnvironment.Normalize(File.ReadAllText(path));
        var secondUuidLine = secondContent.Split('\n')
            .Single(static line => line.StartsWith("uuid=", StringComparison.Ordinal));
        Assert.Equal(uuidLine, secondUuidLine);
        Assert.True(second.Changed);
        Assert.NotEqual(Guid.Empty, uuid);

        if (OperatingSystem.IsLinux())
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(path));
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(environment.Paths.NetworkManagerConnectionDirectory));
        }
    }

    /// <summary>
    /// Disables an address family that has no owned addresses.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DisablesAddressFamilyWithoutAddresses()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new NetworkManagerBackend(
            new IfupdownScriptedProcessRunner(),
            environment.NetworkManagerOptions);

        await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", null, "10.100.0.1/32")],
            PersistenceApplyContext.Default);

        var path = Path.Combine(environment.Paths.NetworkManagerConnectionDirectory, "dn42-dummy0.nmconnection");
        var content = NetworkBackendTestEnvironment.Normalize(File.ReadAllText(path));
        Assert.Contains("[ipv4]\nmethod=manual\naddress1=10.100.0.1/32\n", content, StringComparison.Ordinal);
        Assert.Contains("[ipv6]\nmethod=disabled\n", content, StringComparison.Ordinal);
    }

    /// <summary>
    /// Creates a physical hook and a virtual MTU hook without duplicating addresses.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task GeneratesHookForPhysicalAndVirtualSettings()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new NetworkManagerBackend(
            new IfupdownScriptedProcessRunner(),
            environment.NetworkManagerOptions);

        var result = await backend.ApplyAsync(
            [
                NetworkBackendTestEnvironment.Physical("eth0", 1500, "10.100.0.1/32"),
                NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.2/32")
            ],
            PersistenceApplyContext.Default);

        Assert.True(File.Exists(environment.Paths.HookScriptPath));
        var hook = NetworkBackendTestEnvironment.Normalize(File.ReadAllText(environment.Paths.HookScriptPath));
        Assert.Contains("ip link set dev \"$1\" mtu 1500", hook, StringComparison.Ordinal);
        Assert.Contains("ip addr replace 10.100.0.1/32 dev \"$1\"", hook, StringComparison.Ordinal);
        Assert.Contains("        dummy0)\n", hook, StringComparison.Ordinal);
        Assert.Contains("ip link set dev \"$1\" mtu 1420", hook, StringComparison.Ordinal);
        Assert.DoesNotContain("ip addr replace 10.100.0.2/32", hook, StringComparison.Ordinal);
        Assert.Contains(environment.Paths.HookScriptPath, result.WrittenFiles);
    }

    /// <summary>
    /// Warns instead of failing when nmcli cannot reload the profiles.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task WarnsWhenNmcliReloadFails()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner(call =>
            call.FileName == "nmcli"
                ? IfupdownScriptedProcessRunner.Error("NetworkManager is not running", 8)
                : IfupdownScriptedProcessRunner.Ok());
        var backend = new NetworkManagerBackend(runner, environment.NetworkManagerOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
            PersistenceApplyContext.Default);

        Assert.True(File.Exists(Path.Combine(environment.Paths.NetworkManagerConnectionDirectory, "dn42-dummy0.nmconnection")));
        Assert.Contains(result.Warnings, warning => warning.Contains("exit code 8", StringComparison.Ordinal));
    }

    /// <summary>
    /// Warns when nmcli is unavailable but still writes the keyfile.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task WarnsWhenNmcliIsUnavailable()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner(call =>
            call.FileName == "nmcli"
                ? throw new Win32Exception(2, "The system cannot find the file specified.")
                : IfupdownScriptedProcessRunner.Ok());
        var backend = new NetworkManagerBackend(runner, environment.NetworkManagerOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
            PersistenceApplyContext.Default);

        Assert.Contains(result.Warnings, warning => warning.Contains("not available", StringComparison.Ordinal));
    }

    /// <summary>
    /// Refuses to overwrite an unmanaged keyfile.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RefusesToOverwriteUnmanagedKeyfile()
    {
        using var environment = new NetworkBackendTestEnvironment();
        Directory.CreateDirectory(environment.Paths.NetworkManagerConnectionDirectory);
        var path = Path.Combine(environment.Paths.NetworkManagerConnectionDirectory, "dn42-dummy0.nmconnection");
        File.WriteAllText(path, "[connection]\nid=handwritten\n");
        var backend = new NetworkManagerBackend(
            new IfupdownScriptedProcessRunner(),
            environment.NetworkManagerOptions);

        await Assert.ThrowsAsync<NetworkPersistenceException>(
            () => backend.ApplyAsync(
                [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
                PersistenceApplyContext.Default));
        Assert.Equal("[connection]\nid=handwritten\n", File.ReadAllText(path));
    }

    /// <summary>
    /// Rollback restores the previous keyfile content.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RollbackRestoresPreviousKeyfile()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var backend = new NetworkManagerBackend(
            new IfupdownScriptedProcessRunner(),
            environment.NetworkManagerOptions);
        await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
            PersistenceApplyContext.Default);
        var path = Path.Combine(environment.Paths.NetworkManagerConnectionDirectory, "dn42-dummy0.nmconnection");
        var previous = File.ReadAllText(path);

        var second = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1400, "10.100.0.2/32")],
            PersistenceApplyContext.Default);
        var rollback = await backend.RollbackAsync(second.Snapshot);

        Assert.True(rollback.Succeeded);
        Assert.Equal(previous, File.ReadAllText(path));
    }

    /// <summary>
    /// Dry-run does not write a keyfile or invoke nmcli.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DryRunDoesNotWriteOrReload()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var runner = new IfupdownScriptedProcessRunner();
        var backend = new NetworkManagerBackend(runner, environment.NetworkManagerOptions);

        var result = await backend.ApplyAsync(
            [NetworkBackendTestEnvironment.Dummy("dummy0", 1420, "10.100.0.1/32")],
            new PersistenceApplyContext { DryRun = true });

        Assert.True(result.Changed);
        Assert.False(Directory.Exists(environment.Paths.NetworkManagerConnectionDirectory));
        Assert.Empty(runner.Calls);
    }
}
