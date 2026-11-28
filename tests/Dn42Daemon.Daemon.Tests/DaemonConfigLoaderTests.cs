using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Daemon.Configuration;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>
/// Contains unit tests for daemon config loader.
/// </summary>
public sealed class DaemonConfigLoaderTests
{
    /// <summary>
    /// Rejects legacy configuration instead of activating a TCP listener.
    /// </summary>
    [Fact]
    public void LegacyConfigRequiresExplicitMigration()
    {
        var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"), "daemon.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{"schemaVersion":1,"nodeName":"cn1","listen":["http://127.0.0.1:8787"]}""");
        try
        {
            var result = Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Load(path));
            Assert.Contains("Migrate daemon.json to schemaVersion 2", result.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    /// <summary>
    /// Audit anchor requires endpoint when enabled.
    /// </summary>
    [Fact]
    public void AuditAnchorRequiresEndpointWhenEnabled()
    {
        var config = new DaemonConfiguration
        {
            NodeName = "cn1",
            AuditAnchor = new AuditAnchorOptions { Enabled = true, Endpoint = null }
        };

        Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Validate(config));
    }

    /// <summary>
    /// Valid SSH application configuration loads.
    /// </summary>
    [Fact]
    public void ValidSshConfigLoads()
    {
        var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"), "daemon.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var config = new DaemonConfiguration
        {
            NodeName = "cn1",
            Storage = new StorageOptions { Root = Path.GetDirectoryName(path)! },
            SshAccess = new SshAccessOptions
            {
                Principals = [new SshAccessPrincipal { Uid = 1001, Account = "dn42-operator", Role = "Admin" }]
            }
        };
        var typeInfo = Dn42JsonContext.Default.GetTypeInfo(typeof(DaemonConfiguration)) as JsonTypeInfo<DaemonConfiguration>
            ?? throw new InvalidOperationException();
        File.WriteAllText(path, JsonSerializer.Serialize(config, typeInfo));

        try
        {
            var loaded = DaemonConfigLoader.Load(path);
            Assert.Equal("cn1", loaded.NodeName);
            Assert.Equal(1001U, Assert.Single(loaded.SshAccess.Principals).Uid);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }
    /// <summary>
    /// Minimal hand written config gets section defaults.
    /// </summary>
    [Fact]
    public void MinimalHandWrittenConfigGetsSectionDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"), "daemon.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Only the required fields are present. The default SSH policy denies remote application access.
        File.WriteAllText(
            path,
            """
            {
              "schemaVersion": 2,
              "nodeName": "cn1"
            }
            """);

        try
        {
            var loaded = DaemonConfigLoader.Load(path);

            Assert.Equal("cn1", loaded.NodeName);
            Assert.NotNull(loaded.Storage);
            Assert.NotNull(loaded.Bird);
            Assert.NotNull(loaded.Network);
            Assert.NotNull(loaded.Security);
            Assert.NotNull(loaded.AuditAnchor);
            Assert.NotNull(loaded.Tools);
            Assert.NotNull(loaded.Logging);
            Assert.False(loaded.AuditAnchor.Enabled);
            Assert.Equal("/etc/bird", loaded.Bird.Root);
            Assert.Equal("ifup", loaded.Tools.IfUpBinary);
            Assert.Empty(loaded.SshAccess.Principals);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    /// <summary>Loads existing BIRD configuration without requiring the new query fields.</summary>
    [Fact]
    public void ExistingBirdSectionGetsBatchedQueryDefaults()
    {
        var document = JsonSerializer.SerializeToNode(new DaemonConfiguration { NodeName = "cn1" },
            Dn42JsonContext.Default.DaemonConfiguration)!;
        var bird = document["bird"]!.AsObject();
        Assert.True(bird.Remove("querySocketPath"));
        Assert.True(bird.Remove("queryRefreshSeconds"));
        var configuration = JsonSerializer.Deserialize(document, Dn42JsonContext.Default.DaemonConfiguration)!;
        DaemonConfigLoader.Validate(configuration);
        Assert.Equal("/run/bird/bird.ctl", configuration.Bird.QuerySocketPath);
        Assert.Equal(15, configuration.Bird.QueryRefreshSeconds);
    }

    /// <summary>Validates a configured query endpoint and refresh rate before startup.</summary>
    /// <param name="socketPath">The administrator's configured socket path.</param>
    /// <param name="seconds">The refresh interval in seconds.</param>
    /// <param name="expectedError">The invalid field, or null for a valid configuration.</param>
    [Theory]
    [InlineData("/run/custombird/query.ctl", 5, null)]
    [InlineData("/run/custombird/query.ctl", 60, null)]
    [InlineData("bird.ctl", 15, "querySocketPath")]
    [InlineData("/run/bird\0.ctl", 15, "querySocketPath")]
    [InlineData("/run/bird.ctl", 4, "queryRefreshSeconds")]
    [InlineData("/run/bird.ctl", 61, "queryRefreshSeconds")]
    public void ValidatesBirdQueryOptions(string socketPath, int seconds, string? expectedError)
    {
        var configuration = new DaemonConfiguration
        {
            NodeName = "cn1",
            Bird = new BirdOptions { QuerySocketPath = socketPath, QueryRefreshSeconds = seconds }
        };
        if (expectedError is null)
        {
            DaemonConfigLoader.Validate(configuration);
        }
        else
        {
            var exception = Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Validate(configuration));
            Assert.Contains(expectedError, exception.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>Loads omitted BIRD settings from the model defaults.</summary>
    [Fact]
    public void PartialBirdSectionRetainsDefaults()
    {
        var config = DaemonConfigLoader.Normalize(JsonSerializer.Deserialize(
            """{"schemaVersion":2,"nodeName":"cn1","bird":{"queryRefreshSeconds":30}}""",
            Dn42JsonContext.Default.DaemonConfiguration)!);

        DaemonConfigLoader.Validate(config);
        Assert.Equal("bird.conf", config.Bird.ConfigFile);
        Assert.Equal("/etc/bird", config.Bird.Root);
        Assert.Equal("/run/bird/bird.ctl", config.Bird.QuerySocketPath);
        Assert.Equal(30, config.Bird.QueryRefreshSeconds);
    }

    /// <summary>Rejects an explicitly empty BIRD configuration file name.</summary>
    [Fact]
    public void ExplicitEmptyBirdConfigFileFailsValidation()
    {
        var config = DaemonConfigLoader.Normalize(JsonSerializer.Deserialize(
            """{"schemaVersion":2,"nodeName":"cn1","bird":{"configFile":""}}""",
            Dn42JsonContext.Default.DaemonConfiguration)!);

        var exception = Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Validate(config));
        Assert.Contains("bird.configFile", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Accepts every supported network backend name without regard to case.
    /// </summary>
    /// <param name="backend">Backend name.</param>
    [Theory]
    [InlineData("ifupdown")]
    [InlineData("systemd-networkd")]
    [InlineData("SYSTEMD-NETWORKD")]
    [InlineData("netplan")]
    [InlineData("NetworkManager")]
    [InlineData("runtime-only")]
    public void AcceptsSupportedNetworkBackend(string backend)
    {
        var config = new DaemonConfiguration
        {
            NodeName = "cn1",
            Network = new NetworkOptions { Backend = backend }
        };

        DaemonConfigLoader.Validate(config);
    }

    /// <summary>
    /// Rejects an unknown network backend instead of silently using runtime-only.
    /// </summary>
    [Fact]
    public void RejectsUnknownNetworkBackend()
    {
        var config = new DaemonConfiguration
        {
            NodeName = "cn1",
            Network = new NetworkOptions { Backend = "networkd" }
        };

        var exception = Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Validate(config));
        Assert.Contains("network.backend", exception.Message, StringComparison.Ordinal);
        Assert.Contains("systemd-networkd", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Fills the network section defaults when a hand-written section is partial.
    /// </summary>
    [Fact]
    public void PartialNetworkSectionGetsDefaults()
    {
        var config = DaemonConfigLoader.Normalize(JsonSerializer.Deserialize(
            """{"schemaVersion":2,"nodeName":"cn1","network":{}}""",
            Dn42JsonContext.Default.DaemonConfiguration)!);

        Assert.Equal("ifupdown", config.Network.Backend);
        Assert.Equal("/etc/network/interfaces", config.Network.InterfacesFile);
        Assert.Equal("/etc/network/interfaces.d", config.Network.InterfacesDirectory);
        Assert.Equal("/etc/network/if-up.d", config.Network.IfUpDirectory);
        DaemonConfigLoader.Validate(config);
    }

    /// <summary>Rejects non-HTTPS URLs and credentials embedded in the audit URL.</summary>
    /// <param name="endpoint">Audit endpoint from a node configuration.</param>
    [Theory]
    [InlineData("http://anchor.example.test/")]
    [InlineData("https://user:password@anchor.example.test/")]
    public void AuditAnchorRequiresHttpsWithoutEmbeddedCredentials(string endpoint)
    {
        var config = new DaemonConfiguration
        {
            NodeName = "cn1",
            AuditAnchor = new AuditAnchorOptions { Enabled = true, Endpoint = endpoint }
        };

        var error = Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Validate(config));
        Assert.Contains("HTTPS", error.Message, StringComparison.Ordinal);
    }

    /// <summary>Applies the same positive timeout range to configuration as to mutations.</summary>
    /// <param name="seconds">Configured confirmation deadline in seconds.</param>
    /// <param name="valid">Whether the deadline is accepted.</param>
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(3600, true)]
    [InlineData(3601, false)]
    public void CommitConfirmTimeoutBounds(int seconds, bool valid)
    {
        var config = new DaemonConfiguration
        {
            NodeName = "cn1",
            Network = new NetworkOptions { CommitConfirmSeconds = seconds }
        };

        if (valid)
        {
            DaemonConfigLoader.Validate(config);
        }
        else
        {
            var error = Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Validate(config));
            Assert.Contains("network.commitConfirmSeconds", error.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>Rejects external include paths that cannot denote an exact file.</summary>
    /// <param name="path">The unsafe path to reject.</param>
    [Theory]
    [InlineData("node-local.conf")]
    [InlineData("/etc/bird/conf.d/*.conf")]
    [InlineData("/etc/bird/conf.d/../shared.conf")]
    public void BirdIncludePathsRequireExactAbsoluteNames(string path)
    {
        var configuration = new DaemonConfiguration
        {
            NodeName = "cn1",
            Bird = new BirdOptions { Enabled = false, AllowedNodeIncludes = [path] }
        };

        var exception = Assert.Throws<InvalidDataException>(() => DaemonConfigLoader.Validate(configuration));
        Assert.Contains("bird.allowedNodeIncludes", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Copies the configuration while replacing only the network backend.
    /// </summary>
    [Fact]
    public void WithNetworkBackendPreservesOtherValues()
    {
        var original = new DaemonConfiguration
        {
            NodeName = "cn1",
            SshAccess = new SshAccessOptions
            {
                Principals = [new SshAccessPrincipal { Uid = 1001, Account = "dn42-operator", Role = "Admin" }]
            },
            Storage = new StorageOptions { Root = "/srv/dn42", KeepGenerations = 4 },
            Bird = new BirdOptions { Enabled = false, Root = "/srv/bird" },
            Network = new NetworkOptions
            {
                Backend = "ifupdown",
                CommitConfirmSeconds = 30,
                InterfacesDirectory = "/srv/interfaces.d"
            },
            Logging = new LoggingOptions { Level = "Debug" }
        };

        var overridden = DaemonConfigLoader.WithNetworkBackend(original, "NETPLAN");

        Assert.Equal("netplan", overridden.Network.Backend);
        Assert.Equal(30, overridden.Network.CommitConfirmSeconds);
        Assert.Equal("/srv/interfaces.d", overridden.Network.InterfacesDirectory);
        Assert.Equal("/srv/dn42", overridden.Storage.Root);
        Assert.Equal(4, overridden.Storage.KeepGenerations);
        Assert.False(overridden.Bird.Enabled);
        Assert.Equal("Debug", overridden.Logging.Level);
        Assert.Equal(original.NodeName, overridden.NodeName);
        Assert.Same(original.SshAccess, overridden.SshAccess);
    }

    /// <summary>
    /// Rejects an unknown command-line backend when copying the configuration.
    /// </summary>
    [Fact]
    public void WithNetworkBackendRejectsUnknownValue()
    {
        var config = new DaemonConfiguration { NodeName = "cn1" };

        Assert.Throws<ArgumentException>(
            () => DaemonConfigLoader.WithNetworkBackend(config, "networkd"));
    }
}
