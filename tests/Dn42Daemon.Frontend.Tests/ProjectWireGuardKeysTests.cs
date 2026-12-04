using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Verifies project-scoped WireGuard key storage and multi-node assignment.</summary>
public sealed class ProjectWireGuardKeysTests
{
    /// <summary>A private key serves multiple tunnels on its owning node after reopening the project.</summary>
    [Fact]
    public void PrivateKeySurvivesProjectReloadAndOnlyReachesAssignedTunnels()
    {
        using var session = new FrontendTestSession();
        var other = session.Service.Snapshot!.Project.Nodes.First(static name => name != "cn1");
        session.Service.UpdateNodeResources("cn1", [],
        [
            CreateTunnel("first"), CreateTunnel("second"), CreateTunnel("first", tunnelName: "same-ref"),
            CreateTunnel("unassigned")
        ]);
        session.Service.UpdateNodeResources(other, [], [CreateTunnel("first")]);
        var root = session.Service.ProjectRoot!;
        var store = new ProjectWireGuardKeys(root);
        var manager = new WireGuardKeysViewModel(session.Service.Snapshot, store, session.Dialogs, "cn1");
        var generated = WireGuardKeyGenerator.Generate();
        manager.NewKeyName = "shared";
        manager.ImportValue = generated.PrivateKey + "\n";
        manager.ImportPrivateKeyCommand.Execute(null);
        Assert.Equal(generated.PublicKey, manager.SelectedKey!.PublicKey);
        Assert.All(manager.Targets, static target => Assert.Equal("cn1", target.Target.NodeName));
        Assert.Contains("same-ref", manager.Targets.Single(static target => target.Target.SecretId == "first").Label,
            StringComparison.Ordinal);

        foreach (var target in manager.Targets.Where(static target => target.Target.SecretId != "unassigned"))
        {
            target.IsSelected = true;
        }

        Assert.True(manager.ApplyCommand.CanExecute(null));
        manager.ApplyCommand.Execute(null);
        Assert.False(manager.HasError);
        Assert.False(manager.ApplyCommand.CanExecute(null));
        var savedKey = Assert.Single(store.List());
        Assert.Equal("cn1", savedKey.PrivateNodeName);
        Assert.Equal(2, savedKey.Targets.Count);
        Assert.Throws<ArgumentException>(() =>
            store.ApplyTargets("shared", [new("cn1", "unassigned"), new(other, "first")], []));

        ProjectStore.Save(root, session.Service.Snapshot);
        var reopened = ProjectStore.Load(root);
        session.SecretVault.SetValue("cn1", "unassigned", WireGuardKeyGenerator.Generate().PrivateKey);
        session.SecretVault.SetValue("cn1", "first", WireGuardKeyGenerator.Generate().PrivateKey);
        var manifest = ApplyManifestBuilder.Build(reopened, "cn1", null, session.SecretVault, options: null).Manifest;
        Assert.Equal(generated.PrivateKey, manifest.SecretValues["first"]);
        Assert.Equal(generated.PrivateKey, manifest.SecretValues["second"]);
        Assert.NotEqual(generated.PrivateKey, manifest.SecretValues["unassigned"]);
        Assert.Equal(ContentHash.Sha256Hex(generated.PrivateKey), manifest.Resources.Secrets.Single(
            static key => key.Id == "second").Sha256);
        Assert.Throws<SecretValueMissingException>(() => ApplyManifestBuilder.Build(reopened, other, remoteState: null));
        Assert.DoesNotContain(generated.PrivateKey,
            File.ReadAllText(Path.Combine(root, "nodes", "cn1", "node.json")), StringComparison.Ordinal);

        var matching = new StateSnapshot
        {
            NodeName = "cn1",
            CurrentGenerationId = "generation",
            Resources = manifest.Resources
        };
        Assert.Empty(ApplyManifestBuilder.Build(reopened, "cn1", matching, session.SecretVault, options: null).Manifest.SecretValues);

        var storePath = Path.Combine(root, ".dn42-secrets", "wireguard.json");
        using var document = JsonDocument.Parse(File.ReadAllText(storePath));
        var stored = Assert.Single(document.RootElement.EnumerateObject());
        Assert.Equal(generated.PrivateKey, stored.Value.GetProperty("Value").GetString());
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(storePath));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(Path.GetDirectoryName(storePath)!));
        }
    }

    /// <summary>Assignments can be replaced or removed without changing a sibling reference.</summary>
    /// <returns>The task that verifies removal after confirmation.</returns>
    [Fact]
    public async Task AssignmentsCanBeReplacedThenRemoved()
    {
        using var session = new FrontendTestSession();
        session.Service.UpdateNodeResources("cn1", [], [CreateTunnel("first"), CreateTunnel("second")]);
        var store = new ProjectWireGuardKeys(session.Service.ProjectRoot!);
        var manager = new WireGuardKeysViewModel(session.Service.Snapshot!, store, session.Dialogs, "cn1");
        manager.NewKeyName = "original";
        manager.GenerateCommand.Execute(null);
        Assert.NotNull(manager.SelectedKey!.PublicKey);
        foreach (var target in manager.Targets)
        {
            target.IsSelected = true;
        }

        manager.ApplyCommand.Execute(null);
        var node = session.Service.Snapshot!.Nodes["cn1"];
        var original = store.ReadValues(node)["first"];

        manager.NewKeyName = "replacement";
        manager.GenerateCommand.Execute(null);
        var first = manager.Targets.Single(static row => row.Target.SecretId == "first");
        first.IsSelected = true;
        manager.ApplyCommand.Execute(null);
        Assert.NotEqual(original, store.ReadValues(node)["first"]);
        Assert.Equal(original, store.ReadValues(node)["second"]);

        await manager.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(2, store.List().Count);
        session.Dialogs.ConfirmResult = true;
        await manager.DeleteCommand.ExecuteAsync(null);
        Assert.Single(store.List());
        Assert.False(store.ReadValues(node).ContainsKey("first"));

        Assert.Single(manager.Targets, static row => row.IsSelected).IsSelected = false;
        manager.ApplyCommand.Execute(null);
        Assert.Empty(store.ReadValues(node));
    }

    /// <summary>PSKs are assigned only to peer references and incompatible targets cannot resolve a value.</summary>
    [Fact]
    public void PresharedKeyOnlyUsesPresharedKeyReferences()
    {
        using var session = new FrontendTestSession();
        session.Service.UpdateNodeResources("cn1", [], [CreateTunnel("private", "peer-psk")]);
        var store = new ProjectWireGuardKeys(session.Service.ProjectRoot!);
        var manager = new WireGuardKeysViewModel(session.Service.Snapshot!, store, session.Dialogs, "cn1");
        var key = WireGuardKeyGenerator.Generate();
        manager.NewKeyName = "peer";
        manager.ImportValue = "invalid";
        manager.ImportPresharedKeyCommand.Execute(null);
        Assert.True(manager.HasError);
        Assert.Empty(store.List());

        manager.ImportValue = key.PrivateKey;
        manager.ImportPresharedKeyCommand.Execute(null);
        Assert.False(manager.HasError);
        Assert.Null(manager.SelectedKey!.PublicKey);
        var target = Assert.Single(manager.Targets);
        Assert.Equal("peer-psk", target.Target.SecretId);
        target.IsSelected = true;
        manager.ApplyCommand.Execute(null);

        var node = session.Service.Snapshot!.Nodes["cn1"];
        Assert.Equal(key.PrivateKey, store.ReadValues(node)["peer-psk"]);
        session.Service.UpdateNodeResources("cn1", [], [CreateTunnel("peer-psk")]);
        Assert.Empty(store.ReadValues(session.Service.Snapshot.Nodes["cn1"]));
    }

    /// <summary>Shows only the active node's assigned keys and unassigned project PSKs.</summary>
    [Fact]
    public void KeyManagerScopesKeysAndPresharedAssignmentsToTheActiveNode()
    {
        using var session = new FrontendTestSession();
        session.Service.UpdateNodeResources("cn1", [], [CreateTunnel("private", "local-psk")]);
        session.Service.UpdateNodeResources("cn2", [], [CreateTunnel("private", "remote-psk")]);
        var store = new ProjectWireGuardKeys(session.Service.ProjectRoot!);
        var key = WireGuardKeyGenerator.Generate().PrivateKey;
        store.Add("local-private", key, privateNodeName: "cn1");
        store.Add("remote-private", key, privateNodeName: "cn2");
        store.Add("available-psk", key, privateNodeName: null);
        store.Add("remote-only-psk", key, privateNodeName: null, new WireGuardKeyTarget("cn2", "remote-only"));
        store.Add("shared-psk", key, privateNodeName: null);
        store.ApplyTargets("shared-psk", [new("cn1", "local-psk"), new("cn2", "remote-psk")], []);

        var manager = new WireGuardKeysViewModel(session.Service.Snapshot!, store, session.Dialogs, "cn1");
        Assert.Equal(["available-psk", "local-private", "shared-psk"], manager.Keys.Select(static row => row.Name));
        manager.SelectedKey = Assert.Single(manager.Keys, static row => row.Name == "shared-psk");
        var localAssignment = Assert.Single(manager.Targets);
        Assert.Equal(new WireGuardKeyTarget("cn1", "local-psk"), localAssignment.Target);
        Assert.True(localAssignment.IsSelected);
        localAssignment.IsSelected = false;
        manager.ApplyCommand.Execute(null);

        Assert.DoesNotContain(manager.Keys, static row => row.Name == "shared-psk");
        var shared = Assert.Single(store.List(), static metadata => metadata.Name == "shared-psk");
        Assert.Equal(new WireGuardKeyTarget("cn2", "remote-psk"), Assert.Single(shared.Targets));

        var otherManager = new WireGuardKeysViewModel(session.Service.Snapshot!, store, session.Dialogs, "cn2");
        Assert.Equal(["available-psk", "remote-only-psk", "remote-private", "shared-psk"],
            otherManager.Keys.Select(static row => row.Name));
    }

    /// <summary>Projects without key files stay independent, and an unreadable key store fails closed.</summary>
    [Fact]
    public void KeyStoreIsProjectScopedAndInvalidDataDoesNotRevealValues()
    {
        using var first = new TemporaryProject();
        using var second = new TemporaryProject();
        var store = new ProjectWireGuardKeys(first.Root);
        var privateKey = WireGuardKeyGenerator.Generate().PrivateKey;
        store.Add("primary", privateKey, privateNodeName: "cn1");
        Assert.Throws<InvalidOperationException>(() => store.Add("primary", privateKey, privateNodeName: "cn1"));
        Assert.Empty(new ProjectWireGuardKeys(second.Root).List());

        var path = Path.Combine(first.Root, ".dn42-secrets", "wireguard.json");
        File.WriteAllText(path, "{ \"" + privateKey);
        var exception = Assert.Throws<IOException>(store.List);
        Assert.DoesNotContain(privateKey, exception.Message, StringComparison.Ordinal);
        Assert.Throws<IOException>(() => store.Remove("primary"));
        Assert.Contains(privateKey, File.ReadAllText(path), StringComparison.Ordinal);
    }

    /// <summary>Generating a private key in the tunnel editor leaves the existing reference intact while editing.</summary>
    [Fact]
    public void TunnelEditorGeneratesItsPrivateKeyInTheProject()
    {
        using var session = new FrontendTestSession();
        var store = new ProjectWireGuardKeys(session.Service.ProjectRoot!);
        var original = WireGuardKeyGenerator.Generate().PrivateKey;
        store.Add("existing", original, privateNodeName: "cn1", new WireGuardKeyTarget("cn1", "existing"));
        var tunnel = CreateTunnel("existing");
        session.Service.UpdateNodeResources("cn1", [], [tunnel]);
        var editor = new TunnelEditorViewModel { ProjectKeys = store };
        editor.Load(tunnel, static _ => false, session.SecretVault, "cn1");

        editor.GenerateKeyPairCommand.Execute(null);
        var saved = Assert.Single(store.List(), key => key.Name == editor.PrivateKeyRef);
        Assert.NotEqual("existing", editor.PrivateKeyRef);
        Assert.NotNull(saved.PublicKey);
        Assert.Equal(original, store.ReadValues(session.Service.Snapshot!.Nodes["cn1"])["existing"]);
        Assert.False(session.SecretVault.TryGet("cn1", editor.PrivateKeyRef, out _));

        var changed = editor.TryBuild(out var valid);
        Assert.True(valid);
        Assert.NotNull(changed);
        session.Service.UpdateNodeResources("cn1", [], [changed]);
        var newPrivateKey = store.ReadValues(session.Service.Snapshot.Nodes["cn1"])[editor.PrivateKeyRef];
        Assert.Equal(saved.PublicKey, WireGuardKeyGenerator.DerivePublicKey(newPrivateKey));
    }

    /// <summary>Creates a valid tunnel with a private key and an optional peer key reference.</summary>
    /// <param name="privateReference">The private key reference.</param>
    /// <param name="peerReference">The optional preshared key reference.</param>
    /// <param name="tunnelName">An optional tunnel name distinct from the private key reference.</param>
    /// <returns>The desired WireGuard tunnel.</returns>
    private static TunnelDesired CreateTunnel(string privateReference, string? peerReference = null, string? tunnelName = null)
    {
        return new TunnelDesired
        {
            Id = tunnelName ?? privateReference,
            Name = tunnelName ?? privateReference,
            Kind = TunnelKind.WireGuard,
            DesiredState = DesiredPresence.Up,
            WireGuard = new WireGuardSettings
            {
                PrivateKeyRef = privateReference,
                Peers = peerReference is null
                    ? []
                    : [new WireGuardPeer
                    {
                        PublicKey = WireGuardKeyGenerator.Generate().PublicKey,
                        PresharedKeyRef = peerReference,
                        AllowedIps = ["192.0.2.8/32"]
                    }]
            }
        };
    }
}
