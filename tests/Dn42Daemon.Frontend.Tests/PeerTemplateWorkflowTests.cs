using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.Controls;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using System.Text;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Verifies the project workflows which create, render and synchronize linked peers.</summary>
public sealed class PeerTemplateWorkflowTests
{
    /// <summary>Shows the same editor on both entry points and keeps a draft out of the project until valid.</summary>
    [Fact]
    public async Task CreationAndBothEditEntryPointsUseTheLinkedEditor()
    {
        var host = new PeerDialogHost();
        using var session = new FrontendTestSession(host);
        RegisterTemplate(session);
        var node = session.Service.Snapshot!.NodeBlocks["cn1"];
        var count = node.Blocks.Count;
        host.OnShow = model =>
        {
            var draft = Assert.IsType<LinkedPeerEditorViewModel>(model);
            draft.SelectedTemplate = Assert.Single(draft.AvailableTemplates, choice => choice.Definition is not null);
            draft.SaveCommand.Execute(null);
            Assert.Contains("REMOTE_AS", draft.Status, StringComparison.Ordinal);
            Assert.Equal(count, node.Blocks.Count);
            draft.CancelCommand.Execute(null);
        };
        await session.Peers.AddPeerCommand.ExecuteAsync(null);
        Assert.Equal(count, node.Blocks.Count);
        Assert.False(session.Service.IsDirty);

        host.OnShow = model =>
        {
            var draft = Assert.IsType<LinkedPeerEditorViewModel>(model);
            draft.SelectedTemplate = Assert.Single(draft.AvailableTemplates, choice => choice.Definition is not null);
            draft.Variables.Single(row => row.Name == "REMOTE_AS").Value = "4242420028";
            Assert.Contains("from ui_base", draft.Preview, StringComparison.Ordinal);
            Assert.Contains("hold time 90;", draft.Preview, StringComparison.Ordinal);
            draft.SaveCommand.Execute(null);
        };
        await session.Peers.AddPeerCommand.ExecuteAsync(null);
        Assert.Equal(count + 1, node.Blocks.Count);
        Assert.Equal("ui_4242420028", session.Peers.SelectedPeer!.Name);
        var peer = Assert.Single(node.Blocks, item => item.PeerTemplate is not null);

        host.OnShow = model =>
        {
            var draft = Assert.IsType<LinkedPeerEditorViewModel>(model);
            var hold = draft.Variables.Single(row => row.Name == "HOLD");
            hold.IsOverridden = true;
            hold.Value = "120";
            Assert.Contains("hold time 120;", draft.Preview, StringComparison.Ordinal);
            draft.Content = draft.Content.Replace("    hold", "    # peer note\n    hold", StringComparison.Ordinal);
            draft.SaveCommand.Execute(null);
        };
        await session.Peers.EditPeerCommand.ExecuteAsync(null);
        Assert.Equal("120", node.Blocks.Single(block => block.Id == peer.Id).PeerTemplate!.Overrides["HOLD"]);
        Assert.Equal(0, session.PeerEditorService.ShowCount);

        session.Blocks.SelectedBlock = session.Blocks.Blocks.Single(block => block.Id == peer.Id);
        host.OnShow = model =>
        {
            var draft = Assert.IsType<LinkedPeerEditorViewModel>(model);
            Assert.Contains("# peer note", draft.Content, StringComparison.Ordinal);
            var hold = draft.Variables.Single(row => row.Name == "HOLD");
            hold.IsOverridden = false;
            Assert.Contains("hold time 90;", draft.Preview, StringComparison.Ordinal);
            draft.SaveCommand.Execute(null);
        };
        await session.Blocks.EditBlockCommand.ExecuteAsync(null);
        Assert.False(node.Blocks.Single(block => block.Id == peer.Id).PeerTemplate!.Overrides.ContainsKey("HOLD"));
        Assert.True(session.Service.IsDirty);
        session.Blocks.DeletePeerTemplateCommand.Execute(null);
        Assert.Contains("ui_4242420028", session.Blocks.PeerTemplateStatus, StringComparison.Ordinal);
        Assert.Single(session.Blocks.PeerTemplateOptions);
    }

    /// <summary>Builds identical linked-peer text and content addresses through preview and deployment.</summary>
    [Fact]
    public void PreviewAndManifestUseTheSamePeerText()
    {
        using var session = new FrontendTestSession();
        var block = AddPeer(session);
        var snapshot = session.Service.Snapshot!;
        var preview = BirdPreviewBuilder.Build(new BirdPreviewRequest
        {
            Snapshot = snapshot,
            NodeName = "cn1",
            BirdRoot = session.Settings.BirdRoot
        });
        Assert.True(preview.Success, preview.ErrorMessage);
        var previewPeer = Assert.Single(preview.Blocks, item => item.Id == block.Id);
        var manifest = ApplyManifestBuilder.Build(snapshot, "cn1", null).Manifest;
        var descriptor = Assert.Single(manifest.Bird.Blocks, item => item.Id == block.Id);
        Assert.Equal(previewPeer.Sha256, descriptor.Sha256);
        Assert.Equal(BirdBlockKind.Peer, descriptor.Kind);
        var deployedText = Encoding.UTF8.GetString(manifest.Blobs[descriptor.Sha256]);
        Assert.Equal(previewPeer.RenderedContent, deployedText);
        Assert.Contains("from ui_base", deployedText, StringComparison.Ordinal);
        Assert.DoesNotContain("{{", deployedText, StringComparison.Ordinal);
    }

    /// <summary>Synchronizes matching metadata and protects local bindings from different or absent remote blocks.</summary>
    /// <param name="scenario">Whether the remote peer matches, differs, or is missing.</param>
    [Theory]
    [InlineData("match")]
    [InlineData("differs")]
    [InlineData("missing")]
    public async Task SynchronizationProtectsLinkedPeer(string scenario)
    {
        using var session = new FrontendTestSession();
        var block = AddPeer(session);
        var snapshot = session.Service.Snapshot!;
        var node = snapshot.Nodes["cn1"];
        var manifest = ApplyManifestBuilder.Build(snapshot, "cn1", null).Manifest;
        var blocks = manifest.Bird.Blocks.Where(item => item.Id != block.Id).ToList();
        var descriptor = Assert.Single(manifest.Bird.Blocks, item => item.Id == block.Id);
        if (scenario != "missing")
        {
            blocks.Add(new BirdBlockDescriptor
            {
                Id = descriptor.Id,
                Scope = descriptor.Scope,
                Kind = descriptor.Kind,
                Order = 420,
                Enabled = false,
                Size = descriptor.Size,
                Sha256 = scenario == "match" ? descriptor.Sha256 : new string('a', 64)
            });
        }

        var generation = new GenerationRecord
        {
            Generation = 2,
            GenerationId = "gen-2",
            Actor = "admin",
            CreatedAt = DateTimeOffset.UtcNow,
            BirdConfHash = new string('b', 64),
            Blocks = blocks,
            Assets = manifest.Bird.Assets,
            DisabledGlobalBlockIds = manifest.Bird.DisabledGlobalBlockIds,
            Resources = new DesiredResources { Interfaces = node.Interfaces, Tunnels = node.Tunnels }
        };
        var result = await DeployedConfigurationSync.PrepareAsync(
            snapshot, node, generation, session.Connection, CancellationToken.None);
        var updated = Assert.Single(result.Blocks.Blocks, item => item.Id == block.Id);
        Assert.Same(block.PeerTemplate, updated.PeerTemplate);
        if (scenario == "match")
        {
            Assert.Equal(420, updated.Order);
            Assert.False(updated.Enabled);
            Assert.True(result.Changed);
            Assert.Null(result.SharedWarning);
        }
        else
        {
            Assert.Same(block, updated);
            Assert.False(result.Changed);
            Assert.Contains("linked-test", result.SharedWarning, StringComparison.Ordinal);
        }
    }

    /// <summary>Instantiates the dialog and checks both authoring views have their editor bindings.</summary>
    [AvaloniaFact]
    public void DialogDisplaysTemplateEditorAndLinkedPeerPreview()
    {
        using var session = new FrontendTestSession();
        var definition = RegisterTemplate(session);
        var snapshot = session.Service.Snapshot!;
        var window = new PeerTemplateDialog
        {
            DataContext = new PeerTemplateEditorViewModel(snapshot, definition, static () => { })
        };
        window.Show();
        try
        {
            window.UpdateLayout();
            var source = Assert.Single(window.GetVisualDescendants().OfType<BirdConfigEditor>());
            Assert.Contains("{{peer.REMOTE_AS}}", source.Text, StringComparison.Ordinal);
            Assert.True(source.MaskPlaceholders);

            var peer = AddPeerBlock(session, definition);
            window.DataContext = new LinkedPeerEditorViewModel(snapshot, "cn1", peer, static (_, _, _) => true);
            window.UpdateLayout();
            var preview = Assert.Single(window.GetVisualDescendants().OfType<BirdConfigPreviewText>());
            Assert.Contains("ui_4242420028 from ui_base", preview.Text, StringComparison.Ordinal);
            Assert.Contains(window.GetVisualDescendants().OfType<CheckBox>(), box => box.Content is "覆盖默认值");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Adds the native BGP template and registers the parameterized definition.</summary>
    /// <param name="session">The project to modify.</param>
    /// <returns>The catalog entry.</returns>
    private static PeerTemplateDefinition RegisterTemplate(FrontendTestSession session)
    {
        var snapshot = session.Service.Snapshot!;
        snapshot.GlobalBlocks.Blocks.Add(new BirdBlockDefinition
        {
            Id = "global.ui_base",
            Title = "ui_base",
            Kind = BirdBlockKind.Template,
            Content = "template bgp ui_base { local as 4242420001; ipv4 { import none; export none; }; }"
        });
        var definition = new PeerTemplateDefinition
        {
            Id = "ui-example",
            Title = "UI example",
            Content = """
                protocol bgp ui_{{peer.REMOTE_AS}} from ui_base {
                    neighbor {{peer.ADDRESS}} as {{peer.REMOTE_AS}};
                    hold time {{peer.HOLD}};
                }
                """,
            Variables = new(StringComparer.Ordinal)
            {
                ["REMOTE_AS"] = null,
                ["ADDRESS"] = "192.0.2.28",
                ["HOLD"] = "90"
            }
        };
        Assert.True(PeerTemplates.Save(snapshot, definition).Success);
        session.Blocks.Load(snapshot);
        session.Blocks.SelectedNodeName = "cn1";
        return definition;
    }

    /// <summary>Creates a project with one selected-node peer.</summary>
    /// <param name="session">The test project.</param>
    /// <returns>The linked block.</returns>
    private static BirdBlockDefinition AddPeer(FrontendTestSession session)
    {
        return AddPeerBlock(session, RegisterTemplate(session));
    }

    /// <summary>Appends one linked block to the test node.</summary>
    /// <param name="session">The test project.</param>
    /// <param name="definition">The saved template.</param>
    /// <returns>The linked block.</returns>
    private static BirdBlockDefinition AddPeerBlock(FrontendTestSession session, PeerTemplateDefinition definition)
    {
        var binding = PeerTemplates.CreateBinding(definition,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["REMOTE_AS"] = "4242420028" },
            definition.Content);
        var block = new BirdBlockDefinition
        {
            Id = "node.linked-test",
            Title = "linked-test",
            Kind = BirdBlockKind.Peer,
            PeerTemplate = binding
        };
        session.Service.Snapshot!.NodeBlocks["cn1"].Blocks.Add(block);
        return block;
    }

    /// <summary>Executes a scripted user interaction when a dialog is opened.</summary>
    private sealed class PeerDialogHost : PeerTemplateDialogService
    {
        /// <summary>Gets or sets the interaction to perform.</summary>
        public Action<PeerTemplateDialogViewModel>? OnShow { get; set; }

        /// <summary>Runs the supplied interaction against the actual draft.</summary>
        /// <param name="editor">The draft exposed by the workspace.</param>
        /// <param name="title">The dialog's title.</param>
        /// <returns>A completed task.</returns>
        public override Task ShowAsync(PeerTemplateDialogViewModel editor, string title)
        {
            OnShow?.Invoke(editor);
            return Task.CompletedTask;
        }
    }
}
