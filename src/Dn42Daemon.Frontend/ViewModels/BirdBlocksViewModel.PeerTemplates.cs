using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>Integrates project-local Peer templates with the Bird Blocks workspace.</summary>
public sealed partial class BirdBlocksViewModel
{
    /// <summary>Shows template and linked Peer editors.</summary>
    private readonly PeerTemplateDialogService _peerTemplateDialogs;

    /// <summary>The selected template in the catalog tab.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedPeerTemplate))]
    private PeerTemplateChoice? _selectedPeerTemplate;

    /// <summary>Catalog operation feedback.</summary>
    [ObservableProperty]
    private string _peerTemplateStatus = string.Empty;

    /// <summary>Gets the shared templates and those belonging to the current node.</summary>
    public ObservableCollection<PeerTemplateChoice> PeerTemplateOptions { get; } = [];

    /// <summary>Gets whether the current catalog contains any templates.</summary>
    public bool HasPeerTemplateOptions => PeerTemplateOptions.Count > 0;

    /// <summary>Gets whether the catalog has a selection to preview or edit.</summary>
    public bool HasSelectedPeerTemplate => SelectedPeerTemplate?.Definition is not null;

    /// <summary>Gets whether a template or linked Peer has an open draft.</summary>
    internal bool IsPeerTemplateEditorOpen { get; private set; }

    /// <summary>Creates a new project-shared template draft.</summary>
    /// <returns>The task that represents the editor lifetime.</returns>
    [RelayCommand]
    private Task NewSharedPeerTemplate()
    {
        return NewPeerTemplate(null);
    }

    /// <summary>Creates a template draft for the selected node.</summary>
    /// <returns>The task that represents the editor lifetime.</returns>
    [RelayCommand]
    private Task NewNodePeerTemplate()
    {
        return SelectedNodeName is { } node ? NewPeerTemplate(node) : Task.CompletedTask;
    }

    /// <summary>Edits the selected catalog entry.</summary>
    /// <returns>The task that represents the editor lifetime.</returns>
    [RelayCommand]
    private Task EditPeerTemplate()
    {
        return _snapshot is { } snapshot && SelectedPeerTemplate?.Definition is { } template
            ? ShowTemplateEditor(snapshot, template)
            : Task.CompletedTask;
    }

    /// <summary>Deletes the selected definition when no peer uses it.</summary>
    [RelayCommand]
    private void DeletePeerTemplate()
    {
        if (_snapshot is not { } snapshot || SelectedPeerTemplate?.Definition is not { } template)
        {
            return;
        }

        var references = PeerTemplates.References(snapshot, template).ToArray();
        if (references.Length > 0)
        {
            PeerTemplateStatus = "以下 Peer 仍在使用此模板：" + string.Join("、", references);
            return;
        }

        snapshot.PeerTemplates.Remove(template);
        PublishPeerTemplateChange("已删除 Peer 模板。");
    }

    /// <summary>Shows the creation dialog when the current node has parameterized templates.</summary>
    /// <param name="addBlankPeer">The existing basic creation workflow.</param>
    /// <param name="onCreated">Selects the newly created peer in the owning workspace.</param>
    /// <returns>The task that represents the editor lifetime.</returns>
    internal Task AddTemplatedPeerAsync(Func<bool> addBlankPeer, Action<BlockRowViewModel> onCreated)
    {
        if (_snapshot is not { } snapshot || SelectedNodeName is not { } nodeName)
        {
            return Task.CompletedTask;
        }

        var editor = new LinkedPeerEditorViewModel(snapshot, nodeName, null, (binding, name, enabled) =>
        {
            if (!ReferenceEquals(_snapshot, snapshot) || SelectedNodeName != nodeName)
            {
                return false;
            }

            if (binding is null)
            {
                return addBlankPeer();
            }

            if (AddBlock(BirdBlockKind.Peer, name, string.Empty, peerTemplate: binding, enabled: enabled) is not { } row)
            {
                return false;
            }

            onCreated(row);
            return true;
        });
        return ShowPeerTemplateDialog(editor, "新增 Peer");
    }

    /// <summary>Opens the editor for a linked block from either workspace.</summary>
    /// <param name="row">The selected linked block.</param>
    /// <param name="line">The optional one-based diagnostic line to focus in the source editor.</param>
    /// <param name="column">The one-based editor column, defaulting to the start of the line.</param>
    /// <returns>The task that represents the editor lifetime.</returns>
    internal Task EditLinkedPeerAsync(BlockRowViewModel row, int? line = null, int column = 1)
    {
        if (_snapshot is not { } snapshot || row.NodeName is not { } nodeName ||
            !snapshot.NodeBlocks.TryGetValue(nodeName, out var set) ||
            set.Blocks.Find(block => block.Id == row.Id) is not { PeerTemplate: not null } source)
        {
            return Task.CompletedTask;
        }

        var editor = new LinkedPeerEditorViewModel(snapshot, nodeName, source, (binding, name, enabled) =>
        {
            var index = set.Blocks.IndexOf(source);
            if (!ReferenceEquals(_snapshot, snapshot) || index < 0 || binding is null)
            {
                return false;
            }

            set.Blocks[index] = new BirdBlockDefinition
            {
                Id = source.Id,
                Title = name,
                Kind = source.Kind,
                Order = source.Order,
                Enabled = enabled,
                ReplacesGlobalBlockId = source.ReplacesGlobalBlockId,
                PeerTemplate = binding
            };
            PublishPeerTemplateChange("已应用关联 Peer 的修改。", row.Key);
            return true;
        }, () => ReferenceEquals(_snapshot, snapshot) && DeleteBlock(row))
        {
            InitialLine = line,
            InitialColumn = column
        };
        return ShowPeerTemplateDialog(editor, "关联 Peer 编辑器");
    }

    /// <summary>Builds a new draft in the specified scope.</summary>
    /// <param name="nodeName">The owning node or null for project scope.</param>
    /// <returns>The task that represents the editor lifetime.</returns>
    private Task NewPeerTemplate(string? nodeName)
    {
        if (_snapshot is not { } snapshot)
        {
            return Task.CompletedTask;
        }

        var draft = new PeerTemplateDefinition
        {
            Id = "peer-" + Guid.NewGuid().ToString("N"),
            Title = string.Empty,
            NodeName = nodeName,
            Content = """
                protocol bgp peer_{{peer.REMOTE_AS}} {
                    local as {{INTAS}};
                    neighbor {{peer.REMOTE_IP}} as {{peer.REMOTE_AS}};
                    ipv6 {
                        import none;
                        export none;
                    };
                }
                """,
            Variables = new(StringComparer.Ordinal)
            {
                ["REMOTE_AS"] = null,
                ["REMOTE_IP"] = null
            }
        };
        return ShowTemplateEditor(snapshot, draft);
    }

    /// <summary>Opens a template draft and refreshes the project when it is applied.</summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="template">The template draft or existing definition.</param>
    /// <returns>The task that represents the editor lifetime.</returns>
    private Task ShowTemplateEditor(ProjectSnapshot snapshot, PeerTemplateDefinition template)
    {
        var editor = new PeerTemplateEditorViewModel(snapshot, template, () =>
        {
            Trace.TraceInformation("Applied peer template {0} in scope {1}.", template.Id, template.NodeName ?? "shared");
            PublishPeerTemplateChange("已应用模板及关联 Peer 的变更。");
            SelectedPeerTemplate = PeerTemplateOptions.FirstOrDefault(choice =>
                choice.Definition?.NodeName == template.NodeName && choice.Definition?.Id == template.Id);
        });
        return ShowPeerTemplateDialog(editor, "Peer 模板编辑器");
    }

    /// <summary>Blocks project auto-sync while an authoring dialog holds a draft.</summary>
    /// <param name="editor">The editor draft.</param>
    /// <param name="title">The window title.</param>
    /// <returns>The task that represents the editor lifetime.</returns>
    private async Task ShowPeerTemplateDialog(PeerTemplateDialogViewModel editor, string title)
    {
        IsPeerTemplateEditorOpen = true;
        try
        {
            await _peerTemplateDialogs.ShowAsync(editor, title);
        }
        finally
        {
            IsPeerTemplateEditorOpen = false;
        }
    }

    /// <summary>Refreshes the catalog for the current node.</summary>
    private void RefreshPeerTemplateCatalog()
    {
        var selected = SelectedPeerTemplate?.Definition;
        PeerTemplateOptions.Clear();
        if (_snapshot is { } snapshot)
        {
            foreach (var template in PeerTemplates.Available(snapshot, SelectedNodeName))
            {
                PeerTemplateOptions.Add(PeerTemplateChoice.From(template));
            }
        }

        SelectedPeerTemplate = PeerTemplateOptions.FirstOrDefault(choice =>
            choice.Definition?.NodeName == selected?.NodeName && choice.Definition?.Id == selected?.Id)
            ?? PeerTemplateOptions.FirstOrDefault();
        OnPropertyChanged(nameof(HasPeerTemplateOptions));
    }

    /// <summary>Marks a successful change dirty and refreshes dependent views.</summary>
    /// <param name="message">Feedback to display in the workspace.</param>
    /// <param name="blockKey">The selection to restore after rebuilding rows.</param>
    private void PublishPeerTemplateChange(string message, string? blockKey = null)
    {
        _project.MarkDirty();
        LoadNodeBlocks();
        if (blockKey is not null)
        {
            SelectedBlock = VisibleBlocks.FirstOrDefault(row => row.Key == blockKey) ?? SelectedBlock;
        }

        PeerTemplateStatus = message;
        BlocksChanged?.Invoke(this, EventArgs.Empty);
    }
}
