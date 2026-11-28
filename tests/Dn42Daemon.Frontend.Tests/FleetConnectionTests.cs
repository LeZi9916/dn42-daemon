using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Exercises local SSH enrollment and the fleet connection entry point.</summary>
public sealed class FleetConnectionTests
{
    /// <summary>A canonical test SSH host key fingerprint.</summary>
    internal const string HostPin = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    /// <summary>
    /// Imported settings are ignored and only an explicitly saved local profile enables SSH.
    /// </summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task ConnectUsesOnlyTheLocallyEnrolledProfile()
    {
        using var session = new FrontendTestSession();
        await session.Connection.DisconnectAsync();
        var nodeName = session.Fleet.Nodes.First().Name;
        var existing = session.Service.Snapshot!.Nodes[nodeName];
        session.Service.Snapshot.Nodes[nodeName] = new NodeConfiguration
        {
            Name = nodeName,
            Identity = existing.Identity,
            Connection = new NodeConnectionSettings
            {
                UseSshTunnel = true,
                SshHost = "unapproved.example",
                SshUser = "operator",
                ClientSshPrivateKeyPath = "/unapproved/key"
            }
        };
        session.Fleet.Load(session.Service.Snapshot);
        session.Fleet.SelectedNode = session.Fleet.Nodes.First();
        var connection = session.Fleet.Connection;

        Assert.False(connection.CanConnect);
        Assert.Equal(NodeEndpoint.NotConfigured, connection.AddressText);

        session.NodeEditorService.InteractAsync = async editor =>
        {
            var draft = Assert.IsType<SshProfileEditorViewModel>(editor.SshProfile);
            draft.Host = "approved.example";
            draft.User = "operator";
            draft.HostFingerprint = "not-a-sha256-fingerprint";
            draft.KeySourceIndex = 1;
            draft.AgentFingerprint = HostPin;
            await editor.SaveCommand.ExecuteAsync(null);
            Assert.True(editor.HasErrors);
            Assert.Equal(1, editor.SelectedEditorTab);
            Assert.Null(session.ProfileStore.Find(nodeName));

            draft.HostFingerprint = HostPin;
            return await SaveAsync(editor);
        };
        await session.Fleet.EditNodeCommand.ExecuteAsync(null);
        Assert.False(session.Service.IsDirty);
        Assert.True(connection.CanConnect);
        await connection.ConnectCommand.ExecuteAsync(null);
        Assert.True(connection.IsConnected);
        Assert.Equal("approved.example", session.Connection.ActiveProfile!.SshHost);
        Assert.Equal(HostPin, session.Connection.ActiveProfile.SshAgentKeyFingerprint);

        await connection.DisconnectCommand.ExecuteAsync(null);
        Assert.False(session.Connection.IsNodeConnected(nodeName));
    }

    /// <summary>Verifies an SSH-only edit can be retried without mutating the project or the old connection.</summary>
    /// <returns>The editor workflow test.</returns>
    [Fact]
    public async Task LocalWriteFailureLeavesDraftAndConnectionAvailableForRetry()
    {
        using var session = new FrontendTestSession();
        var nodeName = session.Fleet.SelectedNode!.Name;
        var original = Profile(nodeName);
        session.ProfileStore.SaveProfile(original);
        var currentNode = session.Service.Snapshot!.Nodes[nodeName];
        var originalBlocks = session.Service.Snapshot.NodeBlocks[nodeName].Blocks.ToArray();
        var tempPath = session.ProfileStore.StorePath + ".tmp";
        Directory.CreateDirectory(tempPath);

        session.NodeEditorService.InteractAsync = async editor =>
        {
            var draft = Assert.IsType<SshProfileEditorViewModel>(editor.SshProfile);
            Assert.Equal(original.SshHost, draft.Host);
            Assert.Equal(original.SshUser, draft.User);
            Assert.Equal(original.SshHostKeyFingerprint, draft.HostFingerprint);
            Assert.True(draft.UsesAgent);
            draft.Host = "updated.example";
            Assert.Null(await SaveAsync(editor));
            Assert.True(editor.HasErrors);
            Assert.Equal("updated.example", draft.Host);
            Assert.Equal(original, session.ProfileStore.Find(nodeName));
            Assert.True(session.Connection.IsNodeConnected(nodeName));
            Assert.Same(currentNode, session.Service.Snapshot.Nodes[nodeName]);
            Assert.Equal(originalBlocks, session.Service.Snapshot.NodeBlocks[nodeName].Blocks);
            Assert.False(session.Service.IsDirty);

            Directory.Delete(tempPath);
            return await SaveAsync(editor);
        };
        await session.Fleet.EditNodeCommand.ExecuteAsync(null);

        Assert.Equal("updated.example", session.ProfileStore.Find(nodeName)?.SshHost);
        Assert.False(session.Connection.IsNodeConnected(nodeName));
        Assert.False(session.Service.IsDirty);
        Assert.Same(currentNode, session.Service.Snapshot.Nodes[nodeName]);
        Assert.Equal(1, session.Connection.DisconnectCount);
    }

    /// <summary>Verifies the single save commits local SSH settings before publishing the project draft.</summary>
    /// <returns>The staged project and profile save test.</returns>
    [Fact]
    public async Task CombinedEditKeepsProjectChangesInMemoryUntilProjectSave()
    {
        using var session = new FrontendTestSession();
        var nodeName = session.Fleet.SelectedNode!.Name;
        var original = Profile(nodeName);
        session.ProfileStore.SaveProfile(original);
        var temporaryProfile = session.ProfileStore.StorePath + ".tmp";
        Directory.CreateDirectory(temporaryProfile);

        session.NodeEditorService.InteractAsync = async editor =>
        {
            editor.AddVariableCommand.Execute(null);
            var variable = editor.Variables.Last();
            variable.Name = "EDITOR_TEST";
            variable.Value = "42";
            editor.SshProfile!.User = "updated";
            Assert.Null(await SaveAsync(editor));
            Assert.False(session.Service.IsDirty);
            Assert.False(session.Service.Snapshot!.Nodes[nodeName].Variables?.ContainsKey("EDITOR_TEST") ?? false);
            Assert.Equal(original, session.ProfileStore.Find(nodeName));

            Directory.Delete(temporaryProfile);
            return await SaveAsync(editor);
        };

        await session.Fleet.EditNodeCommand.ExecuteAsync(null);

        Assert.Equal("updated", session.ProfileStore.Find(nodeName)?.SshUser);
        Assert.Equal("42", session.Service.Snapshot!.Nodes[nodeName].Variables!["EDITOR_TEST"]);
        Assert.True(session.Service.IsDirty);
        var readback = new ProjectService();
        readback.Load(session.ProjectRoot);
        Assert.False(readback.Snapshot!.Nodes[nodeName].Variables?.ContainsKey("EDITOR_TEST") ?? false);
        session.Service.Save();
        readback.Load(session.ProjectRoot);
        Assert.Equal("42", readback.Snapshot!.Nodes[nodeName].Variables!["EDITOR_TEST"]);
    }

    /// <summary>Verifies that cancel and unchanged enrollment leave saved profiles and sessions intact.</summary>
    /// <param name="save">Whether to save the unchanged draft or cancel a changed draft.</param>
    /// <returns>The editor workflow test.</returns>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelOrSaveUnchangedDoesNotRewriteLegacyProfile(bool save)
    {
        using var session = new FrontendTestSession();
        var nodeName = session.Fleet.SelectedNode!.Name;
        var original = Profile(nodeName) with
        {
            SshPrivateKeyPath = Path.Combine(session.ProjectRoot, "missing-key"),
            SshAgentKeyFingerprint = string.Empty
        };
        session.ProfileStore.SaveProfile(original);
        var json = File.ReadAllText(session.ProfileStore.StorePath);
        session.NodeEditorService.InteractAsync = async editor =>
        {
            var draft = Assert.IsType<SshProfileEditorViewModel>(editor.SshProfile);
            Assert.Equal(original.SshPrivateKeyPath, draft.PrivateKeyPath);
            if (save)
            {
                return Assert.IsType<NodeEditorResult>(await SaveAsync(editor));
            }

            draft.Host = "discarded.example";
            editor.CancelCommand.Execute(null);
            return null;
        };

        await session.Fleet.EditNodeCommand.ExecuteAsync(null);

        Assert.Equal(json, File.ReadAllText(session.ProfileStore.StorePath));
        Assert.True(session.Connection.IsNodeConnected(nodeName));
        Assert.False(session.Service.IsDirty);
        Assert.Equal(0, session.Connection.DisconnectCount);
    }

    /// <summary>Verifies that connect and test prompt only for a detected encrypted key and retry once.</summary>
    /// <param name="testOnly">Whether the attempt is a connection test.</param>
    /// <param name="scenario">The mock transport and prompt outcome.</param>
    /// <returns>The passphrase workflow test.</returns>
    [Theory]
    [InlineData(false, "encrypted")]
    [InlineData(true, "encrypted")]
    [InlineData(false, "plain")]
    [InlineData(true, "agent")]
    [InlineData(false, "wrong")]
    [InlineData(true, "dismissed")]
    [InlineData(false, "other-node")]
    [InlineData(true, "different-profile")]
    [InlineData(false, "host-key")]
    [InlineData(true, "authentication")]
    [InlineData(true, "unavailable")]
    public async Task PromptsOnlyForEncryptedKeys(bool testOnly, string scenario)
    {
        using var session = new FrontendTestSession();
        await session.Connection.DisconnectAsync();
        var selectedNode = session.Fleet.SelectedNode!;
        var profile = Profile(selectedNode.Name);
        if (scenario != "agent")
        {
            profile = profile with { SshPrivateKeyPath = "/fixture/local-key", SshAgentKeyFingerprint = string.Empty };
        }

        session.ProfileStore.SaveProfile(profile);
        session.Fleet.Connection.Load(selectedNode);
        var attempted = new List<string?>();
        var prompted = 0;
        session.Connection.OnSshAttempt = (actual, passphrase, actualTestOnly) =>
        {
            Assert.Equal(profile, actual);
            Assert.Equal(testOnly, actualTestOnly);
            attempted.Add(passphrase);
            if (scenario is "host-key" or "authentication" or "unavailable")
            {
                var code = scenario == "host-key" ? "ssh_host_key_mismatch" :
                    scenario == "authentication" ? "ssh_authentication_failed" : "ssh_key_unavailable";
                throw new DaemonClientException(code, "Fixture error.");
            }

            if (passphrase is null && scenario is not ("plain" or "agent"))
            {
                throw new DaemonClientException("ssh_key_passphrase_required", "Fixture needs passphrase.");
            }

            if (scenario == "wrong")
            {
                throw new DaemonClientException("ssh_key_unavailable", "Fixture cannot unlock key.");
            }
        };
        session.Dialogs.PassphrasePrompt = (node, token) =>
        {
            Assert.Equal(profile.NodeName, node);
            prompted++;
            if (scenario == "other-node")
            {
                session.Fleet.SelectedNode = session.Fleet.Nodes.First(candidate => candidate != selectedNode);
                Assert.True(token.IsCancellationRequested);
            }

            if (scenario == "different-profile")
            {
                session.ProfileStore.SaveProfile(profile with { SshUser = "different" });
                session.Fleet.Connection.Load(selectedNode);
                Assert.True(token.IsCancellationRequested);
            }

            return Task.FromResult(scenario == "dismissed" ? null : "fixture-passphrase");
        };
        var notices = new TestPublisher();
        session.Fleet.Connection.NotificationPublisher = notices;
        var command = testOnly ? session.Fleet.Connection.TestCommand : session.Fleet.Connection.ConnectCommand;
        await command.ExecuteAsync(null);

        Assert.Equal(scenario is "plain" or "agent" or "host-key" or "authentication" or "unavailable" ? 0 : 1, prompted);
        Assert.Equal(scenario is "encrypted" or "wrong" ? new string?[] { null, "fixture-passphrase" } : [null], attempted);
        Assert.Equal(!testOnly && scenario is ("plain" or "agent" or "encrypted"),
            session.Connection.IsNodeConnected(selectedNode.Name));
        Assert.Equal(scenario is "wrong" or "host-key" or "authentication" or "unavailable",
            notices.Severities.Contains(NotificationSeverity.Error));
        Assert.DoesNotContain("fixture-passphrase", File.ReadAllText(session.ProfileStore.StorePath), StringComparison.Ordinal);
    }

    /// <summary>Prevents using a returned passphrase after changing projects with the same node name.</summary>
    /// <returns>The project scope guard test.</returns>
    [Fact]
    public async Task PassphraseCannotCrossProjectScope()
    {
        using var session = new FrontendTestSession();
        await session.Connection.DisconnectAsync();
        var firstRoot = session.ProjectRoot;
        var secondRoot = Path.Combine(firstRoot, "other-project");
        var scope = firstRoot;
        var store = new ConnectionProfileStore(Path.Combine(firstRoot, "local", "connections.json"), () => scope);
        var node = session.Fleet.SelectedNode!;
        var profile = Profile(node.Name) with
        {
            SshPrivateKeyPath = "/fixture/key",
            SshAgentKeyFingerprint = string.Empty
        };
        store.SaveProfile(profile);
        scope = secondRoot;
        store.SaveProfile(profile);
        scope = firstRoot;
        using var connection = new FleetConnectionViewModel(session.Connection, store, session.Dialogs);
        connection.Load(node);
        session.Connection.OnSshAttempt = (_, passphrase, _) =>
        {
            Assert.Null(passphrase);
            throw new DaemonClientException("ssh_key_passphrase_required", "Encrypted fixture.");
        };
        session.Dialogs.PassphrasePrompt = (_, _) =>
        {
            scope = secondRoot;
            return Task.FromResult<string?>("fixture-passphrase");
        };
        await connection.ConnectCommand.ExecuteAsync(null);

        Assert.Equal(1, session.Connection.ConnectCount);
        Assert.False(session.Connection.IsConnected);
        Assert.False(connection.HasError);
    }

    /// <summary>Records operation severity independently of the UI dispatcher.</summary>
    private sealed class TestPublisher : INotificationPublisher
    {
        /// <summary>Gets the severity of each notification in publication order.</summary>
        public List<NotificationSeverity> Severities { get; } = [];

        /// <inheritdoc />
        public void Publish(string source, string message, NotificationSeverity severity)
        {
            Severities.Add(severity);
        }
    }

    /// <summary>Builds a valid local enrollment using an agent fingerprint.</summary>
    /// <param name="nodeName">The node to enroll.</param>
    /// <returns>The enrollment fixture.</returns>
    private static ConnectionProfileModel Profile(string nodeName)
    {
        return new ConnectionProfileModel
        {
            NodeName = nodeName,
            SshHost = "approved.example",
            SshUser = "operator",
            SshHostKeyFingerprint = HostPin,
            SshAgentKeyFingerprint = HostPin
        };
    }

    /// <summary>Exercises the form save command as the modal window does.</summary>
    /// <param name="editor">The currently open editor.</param>
    /// <returns>The accepted edit, or null when the window should stay open.</returns>
    private static async Task<NodeEditorResult?> SaveAsync(NodeEditorViewModel editor)
    {
        NodeEditorResult? result = null;
        EventHandler<NodeEditorSaveRequestedEventArgs> saved = (_, args) => result = args.Result;
        editor.SaveRequested += saved;
        try
        {
            await editor.SaveCommand.ExecuteAsync(null);
            return result;
        }
        finally
        {
            editor.SaveRequested -= saved;
        }
    }
}
