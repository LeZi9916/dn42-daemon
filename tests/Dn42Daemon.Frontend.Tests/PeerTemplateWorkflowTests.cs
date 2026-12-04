using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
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
            Assert.Contains(draft.Issues, issue => issue.Message.Contains("REMOTE_AS", StringComparison.Ordinal));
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

    /// <summary>Changes a peer's template in place only after the candidate passes validation.</summary>
    [Fact]
    public async Task ExistingPeerCanSwitchTemplatesWithoutChangingBlockIdentity()
    {
        var host = new PeerDialogHost();
        using var session = new FrontendTestSession(host);
        var original = RegisterTemplate(session);
        var target = RegisterAlternateTemplate(session, original.Id, "cn1");
        RegisterAlternateTemplate(session, original.Id, "cn2");
        var snapshot = session.Service.Snapshot!;
        var blocks = snapshot.NodeBlocks["cn1"].Blocks;
        var source = new BirdBlockDefinition
        {
            Id = "node.switch-peer",
            Title = "ui_4242420028",
            Kind = BirdBlockKind.Peer,
            Order = 234,
            Enabled = false,
            PeerTemplate = PeerTemplates.CreateBinding(original, new(StringComparer.Ordinal)
            {
                ["REMOTE_AS"] = "4242420028",
                ["ADDRESS"] = "192.0.2.35"
            }, original.Content.Replace("    hold", "    # saved peer edit\n    hold", StringComparison.Ordinal))
        };
        blocks.Add(source);
        blocks.Add(new BirdBlockDefinition
        {
            Id = "node.existing-peer",
            Title = "alternate_4242420028",
            Kind = BirdBlockKind.Peer,
            Content = "protocol bgp alternate_4242420028 from ui_base { neighbor 192.0.2.100 as 4242420028; }"
        });
        var blockCount = blocks.Count;
        session.Blocks.Load(snapshot);
        session.Blocks.SelectedNodeName = "cn1";
        session.Peers.SelectedPeer = session.Peers.Peers.Single(peer => peer.Block.Id == source.Id);

        host.OnShow = model =>
        {
            var draft = Assert.IsType<LinkedPeerEditorViewModel>(model);
            Assert.True(draft.CanChooseTemplate);
            Assert.Equal(2, draft.AvailableTemplates.Count);
            Assert.Null(draft.SelectedTemplate!.Definition!.NodeName);
            Assert.Contains("# saved peer edit", draft.Content, StringComparison.Ordinal);
            draft.SelectedTemplate = Assert.Single(draft.AvailableTemplates, choice => choice.Definition?.NodeName == "cn1");
            draft.Variables.Single(row => row.Name == "NEIGHBOR").Value = "192.0.2.36";
            draft.CancelCommand.Execute(null);
        };
        await session.Peers.EditPeerCommand.ExecuteAsync(null);
        Assert.Same(source, blocks.Single(block => block.Id == source.Id));
        Assert.False(session.Service.IsDirty);

        session.Blocks.SelectedBlock = session.Blocks.Blocks.Single(block => block.Id == source.Id);
        host.OnShow = model =>
        {
            var draft = Assert.IsType<LinkedPeerEditorViewModel>(model);
            draft.SelectedTemplate = Assert.Single(draft.AvailableTemplates, choice => choice.Definition?.NodeName == "cn1");
            Assert.Equal(target.Content, draft.Content);
            Assert.Equal("4242420028", draft.Variables.Single(row => row.Name == "REMOTE_AS").Value);
            var neighbor = draft.Variables.Single(row => row.Name == "NEIGHBOR");
            draft.SaveCommand.Execute(null);
            Assert.Contains(draft.Issues, issue => issue.Message.Contains("NEIGHBOR", StringComparison.Ordinal));
            Assert.Same(source, blocks.Single(block => block.Id == source.Id));

            neighbor.Value = "192.0.2.36";
            Assert.Contains("hold time 75;", draft.Preview, StringComparison.Ordinal);
            draft.SaveCommand.Execute(null);
            Assert.Contains(draft.Issues, issue => issue.Message.Contains("已在使用", StringComparison.Ordinal));
            Assert.Same(source, blocks.Single(block => block.Id == source.Id));

            draft.Variables.Single(row => row.Name == "REMOTE_AS").Value = "4242420036";
            draft.SaveCommand.Execute(null);
        };
        await session.Blocks.EditBlockCommand.ExecuteAsync(null);

        var updated = blocks.Single(block => block.Id == source.Id);
        var binding = Assert.IsType<PeerTemplateBinding>(updated.PeerTemplate);
        Assert.Equal(blockCount, blocks.Count);
        Assert.Equal(source.Order, updated.Order);
        Assert.Equal(source.Kind, updated.Kind);
        Assert.False(updated.Enabled);
        Assert.Equal("alternate_4242420036", updated.Title);
        Assert.Equal(target.Id, binding.TemplateId);
        Assert.Equal(BirdBlockScope.Node, binding.TemplateScope);
        Assert.Equal(2, binding.Overrides.Count);
        Assert.Equal("4242420036", binding.Overrides["REMOTE_AS"]);
        Assert.Equal("192.0.2.36", binding.Overrides["NEIGHBOR"]);
        Assert.Null(binding.BaseContent);
        Assert.Null(binding.EditedContent);
        Assert.Empty(PeerTemplates.References(snapshot, original));
        Assert.Single(PeerTemplates.References(snapshot, target));
        Assert.True(session.Service.IsDirty);
        Assert.Equal(updated.Id, session.Blocks.SelectedBlock!.Id);
        Assert.Equal(updated.Title, session.Peers.SelectedPeer!.Name);

        session.Service.Save();
        var reloaded = ProjectStore.Load(session.Settings.ProjectRoot!);
        var saved = reloaded.NodeBlocks["cn1"].Blocks.Single(block => block.Id == updated.Id);
        Assert.Equal(BirdBlockScope.Node, saved.PeerTemplate!.TemplateScope);
        var rendered = PeerTemplates.RenderBlock(reloaded, "cn1", saved,
            BirdVariableRenderer.BuildValues(reloaded.Nodes["cn1"]));
        Assert.True(rendered.Success);
        Assert.Contains("protocol bgp alternate_4242420036", rendered.Text, StringComparison.Ordinal);
        Assert.Contains("neighbor 192.0.2.36 as 4242420036;", rendered.Text, StringComparison.Ordinal);
    }

    /// <summary>Lets a linked peer recover when a previously saved template is missing.</summary>
    [Fact]
    public void MissingTemplateCanBeReplacedWithTheOnlyAvailableTemplate()
    {
        using var session = new FrontendTestSession();
        var original = RegisterTemplate(session);
        var block = AddPeerBlock(session, original);
        var snapshot = session.Service.Snapshot!;
        snapshot.PeerTemplates.Clear();
        RegisterAlternateTemplate(session, "replacement", "cn1");
        var draft = new LinkedPeerEditorViewModel(snapshot, "cn1", block, static (_, _, _) => true);

        Assert.Null(draft.SelectedTemplate);
        Assert.True(draft.CanChooseTemplate);
        Assert.False(draft.HasSelection);
        Assert.True(draft.HasIssues);

        draft.SelectedTemplate = Assert.Single(draft.AvailableTemplates);
        Assert.True(draft.IsChangingTemplate);
        Assert.Equal("4242420028", draft.Variables.Single(row => row.Name == "REMOTE_AS").Value);
    }

    /// <summary>Opens the ordinary editor after confirming the blank option, even with a search filter active.</summary>
    [Fact]
    public async Task BlankPeerOpensOrdinaryEditorAfterTheChooserCloses()
    {
        var host = new PeerDialogHost();
        using var session = new FrontendTestSession(host);
        RegisterTemplate(session);
        var blocks = session.Service.Snapshot!.NodeBlocks["cn1"].Blocks;
        var count = blocks.Count;
        session.Peers.SearchText = "no-matching-peer";

        host.OnShow = model => model.CancelCommand.Execute(null);
        await session.Peers.AddPeerCommand.ExecuteAsync(null);
        Assert.Equal(count, blocks.Count);
        Assert.Equal(0, session.PeerEditorService.ShowCount);

        host.OnShow = model =>
        {
            var draft = Assert.IsType<LinkedPeerEditorViewModel>(model);
            Assert.True(draft.IsBlankPeerSelected);
            draft.SaveCommand.Execute(null);
            Assert.Equal(0, session.PeerEditorService.ShowCount);
        };
        await session.Peers.AddPeerCommand.ExecuteAsync(null);

        Assert.Equal(count + 1, blocks.Count);
        var peer = Assert.IsType<PeerRowViewModel>(session.Peers.SelectedPeer);
        Assert.Null(peer.Block.PeerTemplate);
        Assert.True(session.Peers.Editor.HasPeer);
        Assert.Equal(peer.Name, session.Peers.Editor.Name);
        Assert.Equal(1, session.PeerEditorService.ShowCount);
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

    /// <summary>Opens the linked Peer editor and maps the reported column past a symbolic parameter.</summary>
    /// <returns>A task that verifies the editor chosen for an error on a linked block.</returns>
    [AvaloniaFact]
    public async Task ValidationErrorFocusesTheLinkedPeerSource()
    {
        var host = new PeerDialogHost();
        using var session = new FrontendTestSession(host);
        var peer = AddPeer(session);
        session.Service.Save();
        using var main = session.CreateMainViewModel();
        main.Push.SelectedNodeName = "cn1";
        var item = new ValidationItem(new ValidationMessage
        {
            Severity = "error",
            Message = "bird: /etc/bird/bird.conf:50:1 syntax error",
            Target = $"{peer.Id}:2:25"
        });
        main.Push.ValidationMessages.Add(item);

        var caretLine = 0;
        var caretColumn = 0;
        host.OnShow = editor =>
        {
            var dialog = new PeerTemplateDialog { DataContext = editor };
            dialog.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                dialog.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var source = dialog.GetVisualDescendants().OfType<BirdConfigEditor>().Single();
                var caret = source.GetVisualDescendants().OfType<TextEditor>().Single().TextArea.Caret;
                caretLine = caret.Line;
                caretColumn = caret.Column;
            }
            finally
            {
                dialog.Close();
            }
        };

        await main.Push.OpenValidationErrorCommand.ExecuteAsync(item);

        Assert.Equal(2, caretLine);
        Assert.Equal("    neighbor {{peer.ADDRESS}} ".Length + 1, caretColumn);
        Assert.Equal(peer.Id, main.Blocks.SelectedBlock?.Id);
        Assert.Equal(0, session.BlockEditorService.ShowCount);
    }

    /// <summary>Switches the linked editor's visible form and restores each template's draft.</summary>
    [AvaloniaFact]
    public void LinkedEditorTemplateChooserRestoresDraftsAndUpdatesPreview()
    {
        using var session = new FrontendTestSession();
        var original = RegisterTemplate(session);
        var alternate = RegisterAlternateTemplate(session, original.Id, "cn1");
        var block = AddPeerBlock(session, original);
        var window = new PeerTemplateDialog
        {
            DataContext = new LinkedPeerEditorViewModel(session.Service.Snapshot!, "cn1", block, static (_, _, _) => true)
        };
        window.Show();
        try
        {
            UpdateLayout(window);
            var chooser = FindNamedControl<ComboBox>(window, "Peer 模板");
            var hint = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                text => AutomationProperties.GetAutomationId(text) == "PeerTemplateSwitchHint");
            var source = Assert.Single(window.GetVisualDescendants().OfType<BirdConfigEditor>());
            var preview = Assert.Single(window.GetVisualDescendants().OfType<BirdConfigPreviewText>());
            Assert.True(chooser.IsEnabled);
            Assert.False(hint.IsEffectivelyVisible);
            var originalChoice = Assert.IsType<PeerTemplateChoice>(chooser.SelectedItem);
            Assert.Null(originalChoice.Definition!.NodeName);
            var originalDraft = source.Text + "\n# draft on the original template";
            source.SetCurrentValue(BirdConfigEditor.TextProperty, originalDraft);

            var alternateChoice = Assert.Single(chooser.Items.OfType<PeerTemplateChoice>(),
                choice => choice.Definition?.NodeName == "cn1");
            chooser.SetCurrentValue(ComboBox.SelectedItemProperty, alternateChoice);
            UpdateLayout(window);
            Assert.True(hint.IsEffectivelyVisible);
            Assert.Equal(alternate.Content, source.Text);
            var neighbor = FindNamedControl<TextBox>(window, "NEIGHBOR");
            Assert.Contains("invalid", neighbor.Classes);
            neighbor.SetCurrentValue(TextBox.TextProperty, "192.0.2.38");
            UpdateLayout(window);
            Assert.Contains("neighbor 192.0.2.38 as 4242420028;", preview.Text, StringComparison.Ordinal);

            chooser.SetCurrentValue(ComboBox.SelectedItemProperty, originalChoice);
            UpdateLayout(window);
            Assert.False(hint.IsEffectivelyVisible);
            Assert.Equal(originalDraft, source.Text);

            chooser.SetCurrentValue(ComboBox.SelectedItemProperty, alternateChoice);
            UpdateLayout(window);
            Assert.Equal("192.0.2.38", FindNamedControl<TextBox>(window, "NEIGHBOR").Text);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Shows the blank choice and styles only the missing variable inputs in the selected template.</summary>
    /// <param name="darkTheme">Whether to exercise the dark theme.</param>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void CreationDialogUpdatesBlankStateAndMissingVariableStyles(bool darkTheme)
    {
        using var session = new FrontendTestSession();
        var template = RegisterTemplate(session);
        var draft = new LinkedPeerEditorViewModel(session.Service.Snapshot!, "cn1", null, static (_, _, _) => true);
        var window = new PeerTemplateDialog
        {
            DataContext = draft,
            RequestedThemeVariant = darkTheme ? ThemeVariant.Dark : ThemeVariant.Light
        };
        window.Show();
        try
        {
            UpdateLayout(window);
            var chooser = FindNamedControl<ComboBox>(window, "Peer 模板");
            var blankChoice = Assert.IsType<PeerTemplateChoice>(chooser.SelectedItem);
            var blankHelp = Assert.Single(window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text is "普通 BGP Peer");
            var save = Assert.Single(window.GetVisualDescendants().OfType<Button>(),
                button => ReferenceEquals(button.Command, draft.SaveCommand));
            Assert.True(blankHelp.IsEffectivelyVisible);
            Assert.Equal("创建并编辑 Peer", save.Content);
            Assert.True(save.IsEnabled);

            var templateChoice = Assert.Single(chooser.Items.OfType<PeerTemplateChoice>(),
                choice => choice.Definition?.Id == template.Id);
            chooser.SetCurrentValue(ComboBox.SelectedItemProperty, templateChoice);
            UpdateLayout(window);
            var remoteAs = FindNamedControl<TextBox>(window, "REMOTE_AS");
            var hold = FindNamedControl<TextBox>(window, "HOLD");
            var holdOverride = Assert.Single(FindCard(hold).GetVisualDescendants().OfType<CheckBox>());
            var notice = Assert.Single(window.GetVisualDescendants().OfType<Border>(),
                border => border.Classes.Contains("notice") && border.Classes.Contains("danger"));
            Assert.True(window.TryFindResource("AppDanger", window.ActualThemeVariant, out var dangerBrush),
                "The active theme should supply its error brush.");
            Assert.False(blankHelp.IsEffectivelyVisible);
            Assert.Equal("应用 Peer", save.Content);
            Assert.True(notice.IsEffectivelyVisible, "The missing required variable should appear in the notice.");
            Assert.Contains(notice.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("REMOTE_AS", StringComparison.Ordinal) == true
                    && text.Classes.Contains("noticeBody"));
            Assert.True(remoteAs.IsEnabled, "The required input should be editable.");
            Assert.Same(dangerBrush, FindTextBoxBorder(remoteAs).BorderBrush);
            Assert.False(hold.IsEnabled);
            Assert.NotSame(dangerBrush, FindTextBoxBorder(hold).BorderBrush);

            Assert.True(remoteAs.Focus(), "The required input should accept focus.");
            remoteAs.SetCurrentValue(TextBox.TextProperty, "  ");
            UpdateLayout(window);
            Assert.Same(dangerBrush, FindTextBoxBorder(remoteAs).BorderBrush);

            remoteAs.SetCurrentValue(TextBox.TextProperty, "4242420028");
            UpdateLayout(window);
            Assert.NotSame(dangerBrush, FindTextBoxBorder(remoteAs).BorderBrush);
            Assert.False(notice.IsEffectivelyVisible);

            holdOverride.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            UpdateLayout(window);
            Assert.True(hold.IsEnabled);
            Assert.Same(dangerBrush, FindTextBoxBorder(hold).BorderBrush);
            Assert.True(notice.IsEffectivelyVisible);
            Assert.Contains(notice.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("HOLD", StringComparison.Ordinal) == true);

            holdOverride.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            UpdateLayout(window);
            Assert.NotSame(dangerBrush, FindTextBoxBorder(hold).BorderBrush);
            Assert.False(notice.IsEffectivelyVisible);

            chooser.SetCurrentValue(ComboBox.SelectedItemProperty, blankChoice);
            UpdateLayout(window);
            Assert.True(blankHelp.IsEffectivelyVisible);
            Assert.Equal("创建并编辑 Peer", save.Content);
            Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBox>(),
                textBox => textBox.IsEffectivelyVisible && AutomationProperties.GetName(textBox) == "REMOTE_AS");
            Assert.False(notice.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Verifies that each Bird Blocks tab shows only its own creation controls.</summary>
    [AvaloniaFact]
    public void BirdBlocksShowsCreationControlsOnlyForTheActiveTab()
    {
        using var session = new FrontendTestSession();
        var view = new BirdBlocksView { DataContext = session.Blocks };
        var window = new Window { Content = view, Width = 1280, Height = 800 };
        window.Show();
        try
        {
            UpdateLayout(window);
            var tabs = Assert.Single(view.GetVisualDescendants().OfType<TabControl>());
            var addBlock = FindNamedControl<Button>(view, "新增配置块");
            var blockTemplates = FindNamedControl<ComboBox>(view, "配置块模板");
            var addSharedTemplate = FindNamedControl<Button>(view, "新增共享模板");
            var addNodeTemplate = FindNamedControl<Button>(view, "新增节点模板");
            Assert.True(addBlock.IsEffectivelyVisible);
            Assert.True(blockTemplates.IsEffectivelyVisible);
            Assert.False(addSharedTemplate.IsEffectivelyVisible);
            Assert.False(addNodeTemplate.IsEffectivelyVisible);

            SelectTab(tabs, "Peer 模板", window);
            Assert.False(addBlock.IsEffectivelyVisible);
            Assert.False(blockTemplates.IsEffectivelyVisible);
            Assert.True(addSharedTemplate.IsEffectivelyVisible);
            Assert.True(addNodeTemplate.IsEffectivelyVisible);

            SelectTab(tabs, "bird.conf 预览", window);
            Assert.False(addBlock.IsEffectivelyVisible);
            Assert.False(blockTemplates.IsEffectivelyVisible);
            Assert.False(addSharedTemplate.IsEffectivelyVisible);
            Assert.False(addNodeTemplate.IsEffectivelyVisible);

            SelectTab(tabs, "配置块", window);
            Assert.True(addBlock.IsEffectivelyVisible);
            Assert.True(blockTemplates.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Checks the template table and read-only preview use the block catalog's two-column layout.</summary>
    [AvaloniaFact]
    public void PeerTemplateCatalogUsesTheBlockCatalogLayoutAndPreviewsSelection()
    {
        using var session = new FrontendTestSession();
        var view = new BirdBlocksView { DataContext = session.Blocks };
        var window = new Window { Content = view, Width = 1280, Height = 800 };
        window.Show();
        try
        {
            UpdateLayout(window);
            var tabs = Assert.Single(view.GetVisualDescendants().OfType<TabControl>());
            var blocks = Assert.Single(view.GetVisualDescendants().OfType<ListBox>(),
                static list => list.Classes.Contains("table") && list.IsEffectivelyVisible);
            var blockDetail = FindNamedControl<BirdConfigPreviewText>(view, "配置块内容预览");
            var listWidth = FindCard(blocks).Bounds.Width;
            var detailWidth = FindCard(blockDetail).Bounds.Width;

            SelectTab(tabs, "Peer 模板", window);
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),
                static text => text.Text == "没有可用的 Peer 模板" && text.IsEffectivelyVisible);

            var shared = RegisterTemplate(session);
            var node = shared with
            {
                Id = "node-example",
                NodeName = "cn1",
                Title = "节点模板示例",
                Content = shared.Content.Replace("protocol bgp ui_", "protocol bgp node_", StringComparison.Ordinal)
            };
            Assert.True(PeerTemplates.Save(session.Service.Snapshot!, node).Success);
            session.Blocks.Load(session.Service.Snapshot);
            UpdateLayout(window);

            var templates = FindNamedControl<ListBox>(view, "Peer 模板目录");
            var templateDetail = FindNamedControl<BirdConfigPreviewText>(view, "Peer 模板正文预览");
            Assert.True(templates.IsEffectivelyVisible);
            Assert.Contains("table", templates.Classes);
            Assert.Equal(listWidth, FindCard(templates).Bounds.Width, precision: 1);
            Assert.Equal(detailWidth, FindCard(templateDetail).Bounds.Width, precision: 1);
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),
                static text => text.Text == "全局" && text.IsEffectivelyVisible);
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),
                static text => text.Text == "节点" && text.IsEffectivelyVisible);

            templates.SelectedItem = Assert.Single(session.Blocks.PeerTemplateOptions,
                static choice => choice.IsNodeSpecific);
            UpdateLayout(window);
            Assert.Equal(node.Content.ReplaceLineEndings("\n"), templateDetail.Text);
            Assert.True(templateDetail.IsEffectivelyVisible);
            Assert.True(FindNamedControl<Button>(view, "编辑模板").IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Selects a tab and lets its content finish layout.</summary>
    /// <param name="tabs">The Bird Blocks tab control.</param>
    /// <param name="header">The tab header.</param>
    /// <param name="window">The view's host window.</param>
    private static void SelectTab(TabControl tabs, string header, Window window)
    {
        tabs.SelectedItem = Assert.Single(tabs.Items.OfType<TabItem>(), tab => Equals(tab.Header, header));
        UpdateLayout(window);
    }

    /// <summary>Finds a control by its accessibility name.</summary>
    /// <typeparam name="T">The expected control type.</typeparam>
    /// <param name="view">The search root.</param>
    /// <param name="name">The accessibility name.</param>
    /// <returns>The named control.</returns>
    private static T FindNamedControl<T>(Control view, string name) where T : Control
    {
        return Assert.Single(view.GetVisualDescendants().OfType<T>(),
            control => AutomationProperties.GetName(control) == name);
    }

    /// <summary>Finds the card framing a list or detail pane.</summary>
    /// <param name="control">The content of the card.</param>
    /// <returns>The nearest card ancestor.</returns>
    private static Border FindCard(Control control)
    {
        return control.GetVisualAncestors().OfType<Border>().First(static border => border.Classes.Contains("card"));
    }

    /// <summary>Finds the Fluent border that draws the text box outline.</summary>
    /// <param name="textBox">The themed text box.</param>
    /// <returns>The border that draws the outline.</returns>
    private static Border FindTextBoxBorder(TextBox textBox)
    {
        return Assert.Single(textBox.GetVisualDescendants().OfType<Border>(),
            border => border.Name == "PART_BorderElement");
    }

    /// <summary>Flushes binding and layout work for a headless window.</summary>
    /// <param name="window">The window to refresh.</param>
    private static void UpdateLayout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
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

    /// <summary>Registers an alternative with shared parameters and a new required field.</summary>
    /// <param name="session">The project to modify.</param>
    /// <param name="id">The identifier inside the target node's scope.</param>
    /// <param name="nodeName">The node that owns the template.</param>
    /// <returns>The alternate template definition.</returns>
    private static PeerTemplateDefinition RegisterAlternateTemplate(FrontendTestSession session, string id, string nodeName)
    {
        var template = new PeerTemplateDefinition
        {
            Id = id,
            Title = "Alternate",
            NodeName = nodeName,
            Content = """
                protocol bgp alternate_{{peer.REMOTE_AS}} from ui_base {
                    neighbor {{peer.NEIGHBOR}} as {{peer.REMOTE_AS}};
                    hold time {{peer.HOLD}};
                }
                """,
            Variables = new(StringComparer.Ordinal)
            {
                ["REMOTE_AS"] = null,
                ["NEIGHBOR"] = null,
                ["HOLD"] = "75"
            }
        };
        var snapshot = session.Service.Snapshot!;
        Assert.True(PeerTemplates.Save(snapshot, template).Success);
        return Assert.Single(snapshot.PeerTemplates, candidate => candidate.Id == id && candidate.NodeName == nodeName);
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
