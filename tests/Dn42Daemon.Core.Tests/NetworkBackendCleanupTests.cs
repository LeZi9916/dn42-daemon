using Dn42Daemon.Core.Networking.Persistence;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for inactive network backend cleanup.
/// </summary>
public sealed class NetworkBackendCleanupTests
{
    /// <summary>
    /// Removes only managed files from inactive backends.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RemovesInactiveManagedFilesAndKeepsActiveOnes()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var ifupdown = Path.Combine(environment.Paths.IfupdownInterfacesDirectory, "dn42-eth0");
        var ifupdownExtras = Path.Combine(environment.Paths.IfupdownIfUpDirectory, "dn42-extras");
        var netplan = Path.Combine(environment.Paths.NetplanDirectory, "90-dn42-dummy0.yaml");
        var networkManager = Path.Combine(
            environment.Paths.NetworkManagerConnectionDirectory,
            "dn42-dummy0.nmconnection");
        var networkd = Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-dummy0.network");
        var hook = environment.Paths.HookScriptPath;
        var unmanaged = Path.Combine(environment.Paths.NetplanDirectory, "90-dn42-handwritten.yaml");
        Write(ifupdown, "# Managed by dn42-daemon\nauto eth0\n");
        Write(ifupdownExtras, "#!/bin/sh\n# Managed by dn42-daemon\n");
        Write(netplan, "# Managed by dn42-daemon\nnetwork:\n  version: 2\n");
        Write(networkManager, "# Managed by dn42-daemon\n[connection]\n");
        Write(networkd, "# Managed by dn42-daemon\n[Match]\n");
        Write(hook, "#!/bin/sh\n# Managed by dn42-daemon\n");
        Write(unmanaged, "network:\n  version: 2\n");

        var result = await NetworkBackendCleanup.CleanupInactiveAsync(
            NetworkBackendNames.SystemdNetworkd,
            environment.Paths);

        Assert.Contains(ifupdown, result.RemovedFiles);
        Assert.Contains(ifupdownExtras, result.RemovedFiles);
        Assert.Contains(netplan, result.RemovedFiles);
        Assert.Contains(networkManager, result.RemovedFiles);
        Assert.True(File.Exists(networkd));
        Assert.True(File.Exists(hook));
        Assert.True(File.Exists(unmanaged));
        Assert.Empty(result.Warnings);
    }

    /// <summary>
    /// Cleans the other native backends and the shared hook when ifupdown is active.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task IfupdownCleansNativeBackendsAndHook()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var ifupdown = Path.Combine(environment.Paths.IfupdownInterfacesDirectory, "dn42-eth0");
        var ifupdownExtras = Path.Combine(environment.Paths.IfupdownIfUpDirectory, "dn42-extras");
        var hook = environment.Paths.HookScriptPath;
        Write(ifupdown, "# Managed by dn42-daemon\nauto eth0\n");
        Write(ifupdownExtras, "#!/bin/sh\n# Managed by dn42-daemon\n");
        Write(hook, "#!/bin/sh\n# Managed by dn42-daemon\n");

        var result = await NetworkBackendCleanup.CleanupInactiveAsync(
            NetworkBackendNames.Ifupdown,
            environment.Paths);

        Assert.True(File.Exists(ifupdown));
        Assert.True(File.Exists(ifupdownExtras));
        Assert.False(File.Exists(hook));
        Assert.Contains(hook, result.RemovedFiles);
    }

    /// <summary>
    /// Never removes files when runtime-only is selected.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RuntimeOnlyDoesNotClean()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var netplan = Path.Combine(environment.Paths.NetplanDirectory, "90-dn42-dummy0.yaml");
        Write(netplan, "# Managed by dn42-daemon\nnetwork:\n  version: 2\n");

        var result = await NetworkBackendCleanup.CleanupInactiveAsync(
            NetworkBackendNames.RuntimeOnly,
            environment.Paths);

        Assert.True(File.Exists(netplan));
        Assert.Empty(result.RemovedFiles);
        Assert.Contains(
            netplan,
            NetworkBackendCleanup.FindInactiveManagedFiles(NetworkBackendNames.RuntimeOnly, environment.Paths));
    }

    /// <summary>
    /// Keeps unmanaged files with the managed prefix.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task KeepsUnmanagedPrefixedFiles()
    {
        using var environment = new NetworkBackendTestEnvironment();
        var path = Path.Combine(environment.Paths.SystemdNetworkDirectory, "10-dn42-handwritten.network");
        Write(path, "[Match]\nName=eth0\n");

        var files = NetworkBackendCleanup.FindInactiveManagedFiles(
            NetworkBackendNames.Netplan,
            environment.Paths);

        Assert.DoesNotContain(path, files);
        Assert.True(File.Exists(path));
    }

    /// <summary>
    /// Writes a file and creates its parent directory.
    /// </summary>
    /// <param name="path">File path.</param>
    /// <param name="content">File content.</param>
    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}
