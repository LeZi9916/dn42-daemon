using Dn42Daemon.Daemon.Cli;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>
/// Contains tests for the daemon command-line backend override.
/// </summary>
public sealed class CliApplicationTests
{
    /// <summary>
    /// Rejects an unknown backend before loading the configuration.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task RunRejectsUnknownNetworkBackend()
    {
        var exitCode = await CliApplication.RunAsync(
            ["run", "--config", Path.Combine(Path.GetTempPath(), "missing-daemon.json"), "--network-backend", "networkd"],
            TestContext.Current.CancellationToken);

        Assert.Equal(ExitCodes.Usage, exitCode);
    }

    /// <summary>
    /// Rejects a missing backend value.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DoctorRejectsMissingNetworkBackendValue()
    {
        var exitCode = await CliApplication.RunAsync(
            ["doctor", "--network-backend"],
            TestContext.Current.CancellationToken);

        Assert.Equal(ExitCodes.Usage, exitCode);
    }

    /// <summary>
    /// Doctor accepts a supported backend override and applies it to the effective configuration.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DoctorAcceptsSupportedNetworkBackendOverride()
    {
        var root = CreateTempDirectory();
        try
        {
            var path = WriteConfig(root);
            var exitCode = await CliApplication.RunAsync(
                ["doctor", "--config", path, "--network-backend", "netplan"],
                TestContext.Current.CancellationToken);

            Assert.Equal(ExitCodes.Success, exitCode);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Doctor accepts runtime-only with a warning.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DoctorAcceptsRuntimeOnly()
    {
        var root = CreateTempDirectory();
        try
        {
            var path = WriteConfig(root);
            var exitCode = await CliApplication.RunAsync(
                ["doctor", "--config", path, "--network-backend", "runtime-only"],
                TestContext.Current.CancellationToken);

            Assert.Equal(ExitCodes.Success, exitCode);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The SSH bridge rejects arguments that could select a different socket or command.
    /// </summary>
    /// <returns>A task that completes after the command is rejected.</returns>
    [Fact]
    public async Task BridgeRefusesAdditionalArguments()
    {
        var result = await CliApplication.RunAsync(
            ["ssh-stdio", "--config", "unexpected.json"],
            TestContext.Current.CancellationToken);

        Assert.Equal(ExitCodes.Usage, result);
    }

    /// <summary>
    /// Creates a minimal valid daemon configuration file.
    /// </summary>
    /// <param name="root">Temporary root.</param>
    /// <returns>The configuration path.</returns>
    private static string WriteConfig(string root)
    {
        var path = Path.Combine(root, "daemon.json");
        var json =
            $$"""
            {
              "schemaVersion": 2,
              "nodeName": "cn1",
              "storage": {
                "root": "{{root.Replace("\\", "\\\\", StringComparison.Ordinal)}}",
                "runtimeDirectory": "{{Path.Combine(root, "run").Replace("\\", "\\\\", StringComparison.Ordinal)}}",
                "keepGenerations": 10,
                "maxTotalBytes": 536870912
              },
              "bird": {
                "enabled": false,
                "binary": "/usr/sbin/bird",
                "ctl": "/usr/sbin/birdc",
                "root": "{{Path.Combine(root, "bird").Replace("\\", "\\\\", StringComparison.Ordinal)}}",
                "configFile": "bird.conf",
                "blocksDirectory": "blocks",
                "assetsDirectory": "assets",
                "reloadTimeoutSeconds": 30,
                "validationTimeoutSeconds": 15
              }
            }
            """;
        File.WriteAllText(path, json);
        return path;
    }

    /// <summary>
    /// Creates a temporary directory under the test temp root.
    /// </summary>
    /// <returns>The directory path.</returns>
    private static string CreateTempDirectory()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            "dn42-cli-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
