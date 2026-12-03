using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using System.Text.Json.Nodes;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for project store.
/// </summary>
public sealed class ProjectStoreTests
{
    /// <summary>
    /// Import save and reload round trips refs.
    /// </summary>
    [Fact]
    public void ImportSaveAndReloadRoundTripsRefs()
    {
        var root = CreateTempDirectory();
        try
        {
            var imported = ProjectStore.Import(TestPaths.RefsRoot, root);
            Assert.Equal(12, imported.Project.Nodes.Count);

            var snapshot = ProjectStore.Load(root);
            Assert.Equal(12, snapshot.Project.Nodes.Count);
            Assert.Contains(snapshot.Assets, static asset => asset.Id == "legacy.suspended_routes_custom");
            Assert.Contains(snapshot.GlobalBlocks.Blocks, static block => block.Id == "global.conf.d.dn42net.conf");
            Assert.Contains(snapshot.NodeBlocks["cn1"].Blocks, static block => block.Id == "node.id");
            Assert.Equal(4, snapshot.NodeBlocks["cn1"].Blocks.Count(static block => block.Kind == Contracts.Models.BirdBlockKind.Protocol));

            var secondRoot = CreateTempDirectory();
            try
            {
                ProjectStore.Save(secondRoot, snapshot);
                var reloaded = ProjectStore.Load(secondRoot);
                Assert.Equal(snapshot.GlobalBlocks.Blocks.Count, reloaded.GlobalBlocks.Blocks.Count);
                Assert.Equal(
                    snapshot.NodeBlocks["cn1"].Blocks.Count,
                    reloaded.NodeBlocks["cn1"].Blocks.Count);
                Assert.Equal(
                    snapshot.GlobalBlocks.Blocks.Single(static block => block.Id == "global.conf.d.dn42net.conf").Content,
                    reloaded.GlobalBlocks.Blocks.Single(static block => block.Id == "global.conf.d.dn42net.conf").Content);
            }
            finally
            {
                Directory.Delete(secondRoot, recursive: true);
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Import copies legacy scripts.
    /// </summary>
    [Fact]
    public void ImportCopiesLegacyScripts()
    {
        var root = CreateTempDirectory();
        try
        {
            ProjectStore.Import(TestPaths.RefsRoot, root);
            Assert.True(File.Exists(Path.Combine(root, "legacy", "cn1", "update_conf_core.sh")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Load accepts node schema versions one and two and rejects others.
    /// </summary>
    [Fact]
    public void LoadAcceptsNodeSchemaVersionsOneAndTwoAndRejectsOthers()
    {
        var root = CreateTempDirectory();
        try
        {
            WriteNodeProject(root, schemaVersion: 1);
            var legacy = ProjectStore.Load(root);
            Assert.Equal(1, legacy.Nodes["cn1"].SchemaVersion);

            WriteNodeProject(root, schemaVersion: 2);
            var current = ProjectStore.Load(root);
            Assert.Equal(2, current.Nodes["cn1"].SchemaVersion);

            WriteNodeProject(root, schemaVersion: 3);
            Assert.Throws<InvalidDataException>(() => ProjectStore.Load(root));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Resaving a legacy project drops obsolete PGP settings and preserves other node data.
    /// </summary>
    [Fact]
    public void ResavingLegacyNodeDropsPgpSettingsAndPreservesOtherData()
    {
        var root = CreateTempDirectory();
        try
        {
            var snapshot = new ProjectSnapshot
            {
                Project = new ProjectDefinition { Name = "dn42", Nodes = ["cn1"] },
                GlobalBlocks = new BirdBlockSet(),
                NodeBlocks = new Dictionary<string, BirdBlockSet>(StringComparer.Ordinal)
                {
                    ["cn1"] = new BirdBlockSet()
                },
                Nodes = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal)
                {
                    ["cn1"] = new NodeConfiguration
                    {
                        Name = "cn1",
                        Connection = new NodeConnectionSettings
                        {
                            BaseUrl = "https://daemon.example/",
                            ClientSshPrivateKeyPath = "/keys/id_ed25519",
                            ClientSshPrincipal = "admin@example"
                        },
                        Variables = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["PEER_AS"] = "4242420002",
                            ["NODE_LABEL"] = "edge"
                        }
                    }
                }
            };

            ProjectStore.Save(root, snapshot);
            var nodeFile = Path.Combine(ProjectPaths.GetNodePath(root, "cn1"), ProjectPaths.NodeFile);
            var json = JsonNode.Parse(File.ReadAllText(nodeFile))!.AsObject();
            var connection = json["connection"]!.AsObject();
            connection["authenticationMethod"] = "OpenPgp";
            connection["pinnedPgpFingerprint"] = "0123456789ABCDEF0123456789ABCDEF01234567";
            connection["pinnedPgpPublicKeyArmored"] = "obsolete public key";
            connection["clientPgpSecretKeyPath"] = "/keys/admin.asc";
            File.WriteAllText(nodeFile, json.ToJsonString());

            var loaded = ProjectStore.Load(root);
            ProjectStore.Save(root, loaded);

            var saved = JsonNode.Parse(File.ReadAllText(nodeFile))!["connection"]!.AsObject();
            Assert.False(saved.ContainsKey("authenticationMethod"));
            Assert.False(saved.ContainsKey("pinnedPgpFingerprint"));
            Assert.False(saved.ContainsKey("pinnedPgpPublicKeyArmored"));
            Assert.False(saved.ContainsKey("clientPgpSecretKeyPath"));
            Assert.Equal("/keys/id_ed25519", saved["clientSshPrivateKeyPath"]!.GetValue<string>());
            Assert.Equal("https://daemon.example/", loaded.Nodes["cn1"].Connection!.BaseUrl);
            Assert.Equal("admin@example", loaded.Nodes["cn1"].Connection!.ClientSshPrincipal);
            Assert.Equal("4242420002", loaded.Nodes["cn1"].Variables["PEER_AS"]);
            Assert.Equal("edge", loaded.Nodes["cn1"].Variables["NODE_LABEL"]);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Save writes the project manifest after node payloads.
    /// </summary>
    [Fact]
    public void SaveWritesTheProjectManifestAfterNodePayloads()
    {
        var root = CreateTempDirectory();
        try
        {
            var initial = new ProjectSnapshot
            {
                Project = new ProjectDefinition { Name = "first", Nodes = ["cn1"] },
                GlobalBlocks = new BirdBlockSet(),
                NodeBlocks = new Dictionary<string, BirdBlockSet>(StringComparer.Ordinal)
                {
                    ["cn1"] = new BirdBlockSet()
                },
                Nodes = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal)
                {
                    ["cn1"] = new NodeConfiguration { Name = "cn1" }
                }
            };
            ProjectStore.Save(root, initial);
            var projectPath = Path.Combine(root, ProjectPaths.ProjectFile);
            Assert.Contains("\"first\"", File.ReadAllText(projectPath), StringComparison.Ordinal);

            var incomplete = new ProjectSnapshot
            {
                Project = new ProjectDefinition { Name = "second", Nodes = ["cn1", "cn2"] },
                GlobalBlocks = initial.GlobalBlocks,
                NodeBlocks = initial.NodeBlocks,
                Nodes = initial.Nodes
            };

            Assert.Throws<InvalidDataException>(() => ProjectStore.Save(root, incomplete));
            var persisted = File.ReadAllText(projectPath);
            Assert.Contains("\"first\"", persisted, StringComparison.Ordinal);
            Assert.DoesNotContain("\"second\"", persisted, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A scope move preserves the saved source block if its destination cannot be written.</summary>
    /// <param name="sourceGlobal">Whether the saved source is global instead of node-scoped.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedScopeMoveKeepsTheSavedSourceBlock(bool sourceGlobal)
    {
        var root = CreateTempDirectory();
        try
        {
            var snapshot = new ProjectSnapshot
            {
                Project = new ProjectDefinition { Name = "scope test", Nodes = ["cn1"] },
                GlobalBlocks = new BirdBlockSet(),
                NodeBlocks = new Dictionary<string, BirdBlockSet>(StringComparer.Ordinal)
                {
                    ["cn1"] = new BirdBlockSet()
                },
                Nodes = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal)
                {
                    ["cn1"] = new NodeConfiguration { Name = "cn1" }
                }
            };
            var nodeBlocks = snapshot.NodeBlocks["cn1"];
            var source = sourceGlobal ? snapshot.GlobalBlocks : nodeBlocks;
            var destination = sourceGlobal ? nodeBlocks : snapshot.GlobalBlocks;
            var sourceScope = sourceGlobal ? BirdBlockScope.Global : BirdBlockScope.Node;
            var destinationScope = sourceGlobal ? BirdBlockScope.Node : BirdBlockScope.Global;
            var block = new BirdBlockDefinition
            {
                Id = "scope.test",
                Title = "Scope move",
                Content = "# saved"
            };
            source.Blocks.Add(block);
            ProjectStore.Save(root, snapshot);

            var destinationPath = ProjectPaths.GetBlockContentPath(root, destinationScope, sourceGlobal ? "cn1" : null, block.Id);
            Directory.CreateDirectory(destinationPath);
            source.Blocks.Remove(block);
            destination.Blocks.Add(block);

            var failure = Record.Exception(() => ProjectStore.Save(root, snapshot));
            Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
            var saved = ProjectStore.Load(root);
            var savedSource = sourceGlobal ? saved.GlobalBlocks : saved.NodeBlocks["cn1"];
            Assert.Equal(block.Content, Assert.Single(savedSource.Blocks).Content);

            Directory.Delete(destinationPath);
            ProjectStore.Save(root, snapshot);
            var sourcePath = ProjectPaths.GetBlockContentPath(root, sourceScope, sourceGlobal ? null : "cn1", block.Id);
            Assert.False(File.Exists(sourcePath));
            Assert.True(File.Exists(destinationPath));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Save removes deleted node directories after writing the manifest.
    /// </summary>
    [Fact]
    public void SaveRemovesDeletedNodeDirectoriesAfterWritingTheManifest()
    {
        var root = CreateTempDirectory();
        try
        {
            var snapshot = new ProjectSnapshot
            {
                Project = new ProjectDefinition { Name = "dn42", Nodes = ["cn1", "cn2"] },
                GlobalBlocks = new BirdBlockSet(),
                NodeBlocks = new Dictionary<string, BirdBlockSet>(StringComparer.Ordinal)
                {
                    ["cn1"] = new BirdBlockSet(),
                    ["cn2"] = new BirdBlockSet()
                },
                Nodes = new Dictionary<string, NodeConfiguration>(StringComparer.Ordinal)
                {
                    ["cn1"] = new NodeConfiguration { Name = "cn1" },
                    ["cn2"] = new NodeConfiguration { Name = "cn2" }
                }
            };
            ProjectStore.Save(root, snapshot);
            var deletedPath = ProjectPaths.GetNodePath(root, "cn2");
            Assert.True(Directory.Exists(deletedPath));

            snapshot.Project.Nodes.Remove("cn2");
            snapshot.Nodes.Remove("cn2");
            snapshot.NodeBlocks.Remove("cn2");
            ProjectStore.Save(root, snapshot, ["cn2"]);

            Assert.False(Directory.Exists(deletedPath));
            var reloaded = ProjectStore.Load(root);
            Assert.Equal(["cn1"], reloaded.Project.Nodes);
            Assert.DoesNotContain("cn2", reloaded.Nodes.Keys);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Performs write node project.
    /// </summary>
    /// <param name="root">The root.</param>
    /// <param name="schemaVersion">The schema version.</param>
    private static void WriteNodeProject(string root, int schemaVersion)
    {
        File.WriteAllText(
            Path.Combine(root, ProjectPaths.ProjectFile),
            "{\"schemaVersion\":1,\"name\":\"dn42\",\"nodes\":[\"cn1\"]}");
        var nodePath = ProjectPaths.GetNodePath(root, "cn1");
        Directory.CreateDirectory(nodePath);
        File.WriteAllText(
            Path.Combine(nodePath, ProjectPaths.NodeFile),
            "{\"schemaVersion\":" + schemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"name\":\"cn1\"}");
    }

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
