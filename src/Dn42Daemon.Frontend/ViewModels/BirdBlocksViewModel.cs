using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// View model that manages bird Blocks state and user interactions.
/// </summary>
public sealed partial class BirdBlocksViewModel : WorkspaceViewModel
{
    /// <summary>
    /// Backing field that stores the project.
    /// </summary>
    private readonly IProjectService _project;
    /// <summary>
    /// Backing field that stores the settings.
    /// </summary>
    private readonly AppSettings _settings;
    /// <summary>
    /// Backing field that stores the editor.
    /// </summary>
    private readonly BlockEditorViewModel _editor;
    /// <summary>
    /// Backing field that stores the block editor window service.
    /// </summary>
    private readonly IBlockEditorService _blockEditorService;

    /// <summary>The service used to confirm deleting a configuration block.</summary>
    private readonly IDialogService _dialogs;
    /// <summary>
    /// Backing field that stores the templates.
    /// </summary>
    private readonly IReadOnlyList<BlockTemplateOption> _templates = BlockTemplateOption.All;
    /// <summary>
    /// Backing field that stores the snapshot.
    /// </summary>
    private ProjectSnapshot? _snapshot;
    /// <summary>
    /// Backing field that stores the is Loading Project.
    /// </summary>
    private bool _isLoadingProject;
    /// <summary>
    /// Backing field that stores the is Adjusting Order.
    /// </summary>
    private bool _isAdjustingOrder;
    /// <summary>Whether the visible list is being reordered and restoring its selection.</summary>
    private bool _isReorderingVisibleBlocks;
    /// <summary>
    /// Backing field that stores the syncing Global Override.
    /// </summary>
    private bool _syncingGlobalOverride;
    /// <summary>
    /// Backing field that stores the scope Filters.
    /// </summary>
    private readonly IReadOnlyList<ScopeFilterOption> _scopeFilters = ScopeFilterOption.Options;

    /// <summary>
    /// Backing field for the selected Scope Filter observable property.
    /// </summary>
    [ObservableProperty]
    private ScopeFilterOption _selectedScopeFilter = ScopeFilterOption.Default;

    /// <summary>
    /// Backing field for the is Selected Global For Node Disabled observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isSelectedGlobalForNodeDisabled;

    /// <summary>
    /// Backing field for the can Override Selected Global observable property.
    /// </summary>
    [ObservableProperty]
    private bool _canOverrideSelectedGlobal;

    /// <summary>
    /// Backing field for the global Override Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _globalOverrideText = string.Empty;

    /// <summary>
    /// Gets or sets the scope Filters.
    /// </summary>
    public IReadOnlyList<ScopeFilterOption> ScopeFilters => _scopeFilters;

    /// <summary>
    /// Backing field for the selected Node Name observable property.
    /// </summary>
    [ObservableProperty]
    private string? _selectedNodeName;

    /// <summary>
    /// Backing field for the selected Block observable property.
    /// </summary>
    [ObservableProperty]
    private BlockRowViewModel? _selectedBlock;

    /// <summary>
    /// Backing field for the selected Template observable property.
    /// </summary>
    [ObservableProperty]
    private BlockTemplateOption? _selectedTemplate;

    /// <summary>
    /// Backing field for the node Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _nodeSummary = "尚未加载项目。";

    /// <summary>
    /// Backing field for the preview Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _previewText = "尚未生成预览。";

    /// <summary>
    /// Backing field for the preview Hash observable property.
    /// </summary>
    [ObservableProperty]
    private string _previewHash = "—";

    /// <summary>
    /// Backing field for the preview Warnings observable property.
    /// </summary>
    [ObservableProperty]
    private string _previewWarnings = string.Empty;

    /// <summary>
    /// Backing field for the has Preview Warnings observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasPreviewWarnings;

    /// <summary>
    /// Backing field for the preview Status observable property.
    /// </summary>
    [ObservableProperty]
    private string _previewStatus = "尚未生成预览";

    /// <summary>
    /// Backing field for the is Preview Stale observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isPreviewStale;

    /// <summary>
    /// Initializes a new instance of the BirdBlocksViewModel class.
    /// </summary>
    /// <param name="project">The project to use.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="editor">The editor.</param>
    /// <param name="blockEditorService">The block editor window service.</param>
    /// <param name="dialogs">The confirmation dialog service.</param>
    /// <param name="peerTemplateDialogs">The optional template dialog service.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public BirdBlocksViewModel(
        IProjectService project,
        AppSettings settings,
        BlockEditorViewModel editor,
        IBlockEditorService blockEditorService,
        IDialogService dialogs,
        PeerTemplateDialogService? peerTemplateDialogs = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(editor);
        ArgumentNullException.ThrowIfNull(blockEditorService);
        ArgumentNullException.ThrowIfNull(dialogs);

        _project = project;
        _settings = settings;
        _editor = editor;
        _blockEditorService = blockEditorService;
        _dialogs = dialogs;
        _peerTemplateDialogs = peerTemplateDialogs ?? new PeerTemplateDialogService();
        _editor.Saved += OnEditorSaved;
        Preview = new BirdPreviewViewModel(BuildPreviewResult);
        SelectedTemplate = BlockTemplateOption.All[0];
    }

    /// <summary>
    /// Gets or sets the node Names.
    /// </summary>
    public ObservableCollection<string> NodeNames { get; } = [];

    /// <summary>
    /// Gets or sets the blocks.
    /// </summary>
    public ObservableCollection<BlockRowViewModel> Blocks { get; } = [];

    /// <summary>
    /// Gets or sets the visible Blocks.
    /// </summary>
    public ObservableCollection<BlockRowViewModel> VisibleBlocks { get; } = [];

    /// <summary>
    /// Gets a value indicating whether visible Blocks is available.
    /// </summary>
    public bool HasVisibleBlocks => VisibleBlocks.Count > 0;

    /// <summary>
    /// Gets or sets the templates.
    /// </summary>
    public IReadOnlyList<BlockTemplateOption> Templates => _templates;

    /// <summary>
    /// Gets or sets the block Editor.
    /// </summary>
    public BlockEditorViewModel BlockEditor => _editor;

    /// <summary>
    /// Gets or sets the preview.
    /// </summary>
    public BirdPreviewViewModel Preview { get; }

    /// <summary>
    /// Gets a value indicating whether node is available.
    /// </summary>
    public bool HasNode => SelectedNodeName is not null && _snapshot is not null;

    /// <summary>
    /// Raised when project Saved occurs.
    /// </summary>
    public event EventHandler? ProjectSaved;

    /// <summary>
    /// Raised when blocks Changed occurs.
    /// </summary>
    public event EventHandler? BlocksChanged;

    /// <summary>
    /// Raised when block List Changed occurs.
    /// </summary>
    public event EventHandler? BlockListChanged;

    /// <summary>
    /// Raised when block State Changed occurs.
    /// </summary>
    public event EventHandler? BlockStateChanged;

    /// <summary>
    /// Loads the the value.
    /// </summary>
    /// <param name="snapshot">The optional snapshot.</param>
    public void Load(ProjectSnapshot? snapshot)
    {
        _isLoadingProject = true;
        try
        {
            _snapshot = snapshot;
            NodeNames.Clear();
            if (snapshot is not null)
            {
                foreach (var nodeName in snapshot.Project.Nodes)
                {
                    NodeNames.Add(nodeName);
                }
            }

            var previous = SelectedNodeName;
            if (snapshot is null)
            {
                SelectedNodeName = null;
            }
            else if (previous is not null && NodeNames.Contains(previous))
            {
                SelectedNodeName = previous;
            }
            else
            {
                SelectedNodeName = NodeNames.FirstOrDefault();
            }
        }
        finally
        {
            _isLoadingProject = false;
        }

        LoadNodeBlocks();
    }

    /// <summary>
    /// Adds the block.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAddBlock))]
    private void AddBlock()
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        AddBlock(
            SelectedTemplate.Kind,
            $"{SelectedNodeName} {SelectedTemplate.Name}",
            SelectedTemplate.Content);
    }

    /// <summary>
    /// Opens the selected block in the dedicated editor window for editing.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [RelayCommand(CanExecute = nameof(CanEditBlock))]
    private Task EditBlock()
    {
        return SelectedBlock is { } block ? ShowBlockEditorAsync(block, null) : Task.CompletedTask;
    }

    /// <summary>Opens the validated block for the active node and focuses the diagnostic position.</summary>
    /// <param name="nodeName">The node that produced the diagnostic.</param>
    /// <param name="blockId">The configuration block named by the diagnostic.</param>
    /// <param name="line">The one-based source line.</param>
    /// <param name="byteColumn">The optional one-based UTF-8 column in the rendered block.</param>
    /// <returns>Whether the block was found and opened.</returns>
    internal async Task<bool> EditValidationBlockAsync(string nodeName, string blockId, int line, int? byteColumn)
    {
        if (SelectedNodeName != nodeName || Blocks.FirstOrDefault(block => block.Id == blockId) is not { } target)
        {
            return false;
        }

        SelectedScopeFilter = ScopeFilterOption.Default;
        SelectedBlock = target;
        var column = 1;
        if (byteColumn is { } renderedColumn && _snapshot is { } snapshot)
        {
            var set = target.IsGlobal ? snapshot.GlobalBlocks : GetSelectedNodeSet();
            if (set?.Blocks.Find(block => block.Id == blockId) is { } source)
            {
                column = PeerTemplates.FindEditorColumn(snapshot, nodeName, source, line, renderedColumn) ?? 1;
            }
        }

        await ShowBlockEditorAsync(target, line, column);
        return true;
    }

    /// <summary>Shows the editor that owns the selected block's source.</summary>
    /// <param name="block">The selected block.</param>
    /// <param name="line">The optional one-based diagnostic line to focus when the editor opens.</param>
    /// <param name="column">The one-based editor column, defaulting to the start of the line.</param>
    /// <returns>A task that completes when the editor closes.</returns>
    private async Task ShowBlockEditorAsync(BlockRowViewModel block, int? line, int column = 1)
    {
        if (block.PeerTemplate is not null)
        {
            await EditLinkedPeerAsync(block, line, column);
            return;
        }

        _editor.InitialLine = line;
        _editor.InitialColumn = column;
        try
        {
            await _blockEditorService.ShowAsync(_editor);
        }
        finally
        {
            _editor.InitialLine = null;
            _editor.InitialColumn = 1;
            _editor.DiscardScopeChange();
        }
    }

    /// <summary>
    /// Determines whether a block can be edited.
    /// </summary>
    /// <returns>`true` when a block is selected; otherwise, `false`.</returns>
    private bool CanEditBlock()
    {
        return SelectedBlock is not null;
    }

    /// <summary>
    /// Adds a block to the selected node, or to the shared global set. Used by the
    /// Peer manager as well as the Bird Blocks page.
    /// </summary>
    /// <param name="kind">The new block's category.</param>
    /// <param name="title">The display title.</param>
    /// <param name="content">The BIRD source for a regular block.</param>
    /// <param name="global">Whether the regular block is shared.</param>
    /// <param name="peerTemplate">The optional template association for a node Peer.</param>
    /// <param name="enabled">Whether to enable the new block.</param>
    /// <returns>The new row, or null when the target is unavailable.</returns>
    public BlockRowViewModel? AddBlock(
        BirdBlockKind kind,
        string title,
        string content,
        bool global = false,
        PeerTemplateBinding? peerTemplate = null,
        bool enabled = true)
    {
        if (_snapshot is null || (!global && SelectedNodeName is null) ||
            (peerTemplate is not null && (global || kind != BirdBlockKind.Peer)))
        {
            return null;
        }

        BirdBlockSet target;
        string? nodeName;
        if (global)
        {
            target = _snapshot.GlobalBlocks;
            nodeName = null;
        }
        else
        {
            if (!_snapshot.NodeBlocks.TryGetValue(SelectedNodeName!, out var nodeSet))
            {
                return null;
            }

            target = nodeSet;
            nodeName = SelectedNodeName;
        }

        var occupied = GetOccupiedBlocks(_snapshot, target, global);
        var id = CreateBlockId(kind, occupied);
        var maxOrder = target.Blocks.Count == 0 ? 0 : target.Blocks.Max(static block => block.Order);
        target.Blocks.Add(new BirdBlockDefinition
        {
            Id = id,
            Title = string.IsNullOrWhiteSpace(title) ? id : title,
            Kind = kind,
            Order = maxOrder + 10,
            Enabled = enabled,
            Content = content,
            PeerTemplate = peerTemplate
        });

        _project.MarkDirty();
        LoadNodeBlocks();
        var row = Blocks.FirstOrDefault(candidate =>
            string.Equals(candidate.Id, id, StringComparison.Ordinal) &&
            candidate.Scope == (global ? BirdBlockScope.Global : BirdBlockScope.Node) &&
            string.Equals(candidate.NodeName, nodeName, StringComparison.Ordinal));
        if (row is not null && !VisibleBlocks.Contains(row))
        {
            SelectedScopeFilter = ScopeFilterOption.Default;
        }

        if (row is not null)
        {
            SelectedBlock = row;
        }

        IsPreviewStale = true;
        PreviewStatus = "已新增配置块，请重新生成预览。";
        Notify("Bird 配置块", PreviewStatus);
        BlocksChanged?.Invoke(this, EventArgs.Empty);
        return row;
    }

    /// <summary>Confirms deletion of the selected block and removes it from the project draft.</summary>
    /// <returns>The task that completes when the deletion is confirmed or cancelled.</returns>
    [RelayCommand(CanExecute = nameof(CanEditBlock))]
    private async Task DeleteSelectedBlockAsync()
    {
        if (_snapshot is not { } snapshot || SelectedBlock is not { } row)
        {
            return;
        }

        var scope = row.IsGlobal ? "此全局配置块的删除会影响所有节点。" : $"此配置块属于节点“{row.NodeName}”。";
        var confirmed = await _dialogs.ConfirmAsync(
            "删除配置块",
            $"确定删除“{row.Title}”（{row.Id}）吗？\n\n{scope}保存项目后写入磁盘。",
            "删除配置块",
            "取消");
        if (!confirmed)
        {
            return;
        }

        if (!ReferenceEquals(_snapshot, snapshot) || !Blocks.Contains(row) || !DeleteBlock(row))
        {
            Notify("Bird 配置块", "配置块已刷新，请重新选择要删除的块。", NotificationSeverity.Warning);
        }
    }

    /// <summary>Moves an ordinary block to the shared set or the currently selected node.</summary>
    /// <param name="row">The block being edited.</param>
    /// <param name="scope">The destination scope.</param>
    /// <exception cref="InvalidOperationException">The source or destination is no longer available.</exception>
    private void MoveBlockScope(BlockRowViewModel row, BirdBlockScope scope)
    {
        if (_snapshot is not { } snapshot || !ReferenceEquals(snapshot, _project.Snapshot) ||
            !Blocks.Contains(row) || GetSelectedNodeSet() is not { } nodeSet)
        {
            throw new InvalidOperationException("配置块或目标节点已刷新，请重新打开编辑器。");
        }

        var source = row.IsGlobal ? snapshot.GlobalBlocks : nodeSet;
        var index = source.Blocks.FindIndex(block => block.Id == row.Id);
        if (index < 0)
        {
            throw new InvalidOperationException($"配置块“{row.Id}”已不存在。");
        }

        var block = source.Blocks[index];
        var isGlobal = scope == BirdBlockScope.Global;
        var destination = isGlobal ? snapshot.GlobalBlocks : nodeSet;
        var occupied = GetOccupiedBlocks(snapshot, nodeSet, isGlobal)
            .Where(candidate => !ReferenceEquals(candidate, block));
        var moved = new BirdBlockDefinition
        {
            Id = CreateUniqueBlockId(block.Id, occupied),
            Title = block.Title,
            Kind = block.Kind,
            Content = block.Content,
            Enabled = block.Enabled,
            Order = block.Order
        };

        destination.Blocks.Add(moved);
        source.Blocks.RemoveAt(index);
        if (row.IsGlobal)
        {
            RemoveGlobalBlockReferences(row.Id);
        }

        _project.MarkDirty();
        LoadNodeBlocks();
        if (!SelectedScopeFilter.Matches(isGlobal))
        {
            SelectedScopeFilter = ScopeFilterOption.Default;
        }

        SelectedBlock = VisibleBlocks.Single(candidate => candidate.Scope == scope && candidate.Id == moved.Id);
        BlocksChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Removes a block and cleans references that would otherwise make the project
    /// invalid (disabled-global ids and node replacements).
    /// </summary>
    public bool DeleteBlock(BlockRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_snapshot is null)
        {
            return false;
        }

        BirdBlockSet? target = null;
        if (row.Scope == BirdBlockScope.Global)
        {
            target = _snapshot.GlobalBlocks;
        }
        else if (row.NodeName is not null &&
                 _snapshot.NodeBlocks.TryGetValue(row.NodeName, out var nodeSet))
        {
            target = nodeSet;
        }

        if (target is null)
        {
            return false;
        }

        var index = target.Blocks.FindIndex(block =>
            string.Equals(block.Id, row.Id, StringComparison.Ordinal));
        if (index < 0)
        {
            return false;
        }

        target.Blocks.RemoveAt(index);
        if (row.IsGlobal)
        {
            RemoveGlobalBlockReferences(row.Id);
        }
        _project.MarkDirty();
        LoadNodeBlocks();
        IsPreviewStale = true;
        PreviewStatus = "已删除配置块，请重新生成预览。";
        Notify("Bird 配置块", PreviewStatus);
        BlocksChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Removes node overrides referring to a block that has left the shared set.</summary>
    /// <param name="deletedId">The former global block ID.</param>
    private void RemoveGlobalBlockReferences(string deletedId)
    {
        if (_snapshot is null)
        {
            return;
        }

        foreach (var nodeSet in _snapshot.NodeBlocks.Values)
        {
            nodeSet.DisabledGlobalBlockIds.RemoveAll(id =>
                string.Equals(id, deletedId, StringComparison.Ordinal));

            for (var index = 0; index < nodeSet.Blocks.Count; index++)
            {
                var block = nodeSet.Blocks[index];
                if (!string.Equals(block.ReplacesGlobalBlockId, deletedId, StringComparison.Ordinal))
                {
                    continue;
                }

                nodeSet.Blocks[index] = new BirdBlockDefinition
                {
                    Id = block.Id,
                    Title = block.Title,
                    Kind = block.Kind,
                    Order = block.Order,
                    Enabled = block.Enabled,
                    Content = block.Content,
                    PeerTemplate = block.PeerTemplate
                };
            }
        }
    }

    /// <summary>
    /// Performs move Block Up.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanMoveUp))]
    private void MoveBlockUp()
    {
        if (SelectedBlock is null)
        {
            return;
        }

        var index = Blocks.IndexOf(SelectedBlock);
        if (index <= 0)
        {
            return;
        }

        var previous = Blocks[index - 1];
        var currentOrder = SelectedBlock.Order;
        var targetOrder = previous.Order;

        _isAdjustingOrder = true;
        try
        {
            if (targetOrder < currentOrder)
            {
                SelectedBlock.Order = targetOrder;
                previous.Order = currentOrder;
            }
            else
            {
                SelectedBlock.Order = targetOrder - 1;
            }
        }
        finally
        {
            _isAdjustingOrder = false;
        }

        SortBlocks();
        UpdateMoveCommands();
        RefreshRowStates();
        IsPreviewStale = true;
        PreviewStatus = "块顺序已调整，请重新生成预览。";
        Notify("Bird 配置块", PreviewStatus);
        BlockListChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Performs move Block Down.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanMoveDown))]
    private void MoveBlockDown()
    {
        if (SelectedBlock is null)
        {
            return;
        }

        var index = Blocks.IndexOf(SelectedBlock);
        if (index < 0 || index >= Blocks.Count - 1)
        {
            return;
        }

        var next = Blocks[index + 1];
        var currentOrder = SelectedBlock.Order;
        var targetOrder = next.Order;

        _isAdjustingOrder = true;
        try
        {
            if (targetOrder > currentOrder)
            {
                SelectedBlock.Order = targetOrder;
                next.Order = currentOrder;
            }
            else
            {
                SelectedBlock.Order = targetOrder + 1;
            }
        }
        finally
        {
            _isAdjustingOrder = false;
        }

        SortBlocks();
        UpdateMoveCommands();
        RefreshRowStates();
        IsPreviewStale = true;
        PreviewStatus = "块顺序已调整，请重新生成预览。";
        Notify("Bird 配置块", PreviewStatus);
        BlockListChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Performs generate Preview.
    /// </summary>
    [RelayCommand]
    private void GeneratePreview()
    {
        BuildPreview();
    }

    /// <summary>
    /// Handles the selected Node Name Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnSelectedNodeNameChanged(string? value)
    {
        OnPropertyChanged(nameof(HasNode));
        AddBlockCommand.NotifyCanExecuteChanged();

        if (!_isLoadingProject)
        {
            LoadNodeBlocks();
        }
    }

    /// <summary>
    /// Handles the selected Block Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnSelectedBlockChanged(BlockRowViewModel? value)
    {
        if (_isReorderingVisibleBlocks)
        {
            return;
        }

        _editor.Load(value, SelectedNodeName, MoveBlockScope);
        UpdateMoveCommands();
        EditBlockCommand.NotifyCanExecuteChanged();
        DeleteSelectedBlockCommand.NotifyCanExecuteChanged();
        SyncGlobalOverrideState();
    }

    /// <summary>
    /// Handles the selected Scope Filter Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnSelectedScopeFilterChanged(ScopeFilterOption value)
    {
        RefreshVisibleBlocks();
    }

    /// <summary>
    /// Handles the selected Template Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnSelectedTemplateChanged(BlockTemplateOption? value)
    {
        AddBlockCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Loads the node Blocks.
    /// </summary>
    private void LoadNodeBlocks()
    {
        RefreshPeerTemplateCatalog();
        SelectedBlock = null;
        Blocks.Clear();

        if (_snapshot is null || SelectedNodeName is null)
        {
            VisibleBlocks.Clear();
            OnPropertyChanged(nameof(HasVisibleBlocks));
            Preview.Clear("尚未加载项目。");
            NodeSummary = "尚未加载项目。";
            PreviewText = "尚未加载项目。";
            PreviewHash = "—";
            PreviewStatus = "没有可预览的配置";
            SetWarnings([]);
            IsPreviewStale = false;
            OnPropertyChanged(nameof(HasNode));
            AddBlockCommand.NotifyCanExecuteChanged();
            SyncGlobalOverrideState();
            BlockListChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var nodeSet = GetSelectedNodeSet();
        var rows = new List<BlockRowViewModel>();
        foreach (var block in _snapshot.GlobalBlocks.Blocks)
        {
            rows.Add(new BlockRowViewModel(block, BirdBlockScope.Global, null, OnRowEdited));
        }

        if (nodeSet is not null)
        {
            foreach (var block in nodeSet.Blocks)
            {
                var render = block.PeerTemplate is not null
                    ? PeerTemplates.RenderBlock(_snapshot, SelectedNodeName, block,
                        BirdVariableRenderer.BuildValues(_snapshot.Nodes.GetValueOrDefault(SelectedNodeName)
                            ?? new NodeConfiguration { Name = SelectedNodeName }))
                    : null;
                rows.Add(new BlockRowViewModel(block, BirdBlockScope.Node, SelectedNodeName, OnRowEdited, render));
            }
        }

        rows.Sort(CompareRows);
        foreach (var row in rows)
        {
            Blocks.Add(row);
        }

        RefreshRowStates();
        RefreshVisibleBlocks();
        Preview.Clear("点击预览面板的刷新按钮生成当前节点配置。");
        NodeSummary = $"{SelectedNodeName} · {_snapshot.GlobalBlocks.Blocks.Count} 个全局块 · {nodeSet?.Blocks.Count ?? 0} 个节点块";
        PreviewText = "点击“生成预览”查看合并后的 bird.conf。";
        PreviewHash = "—";
        PreviewStatus = "尚未生成预览";
        SetWarnings([]);
        IsPreviewStale = true;
        OnPropertyChanged(nameof(HasNode));
        AddBlockCommand.NotifyCanExecuteChanged();
        BlockListChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Performs matches Scope.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
    private bool MatchesScope(BlockRowViewModel row)
    {
        return SelectedScopeFilter.Matches(row.IsGlobal);
    }

    /// <summary>
    /// Refreshes the visible Blocks.
    /// </summary>
    private void RefreshVisibleBlocks()
    {
        var previous = SelectedBlock;
        SelectedBlock = null;
        VisibleBlocks.Clear();
        foreach (var row in Blocks)
        {
            if (MatchesScope(row))
            {
                VisibleBlocks.Add(row);
            }
        }

        if (previous is not null && VisibleBlocks.Contains(previous))
        {
            SelectedBlock = previous;
        }
        else
        {
            SelectedBlock = VisibleBlocks.FirstOrDefault();
        }

        OnPropertyChanged(nameof(HasVisibleBlocks));
        UpdateMoveCommands();
        SyncGlobalOverrideState();
    }

    /// <summary>Reorders the visible blocks while preserving the selected row and its editor.</summary>
    private void SyncVisibleBlocksOrder()
    {
        var ordered = Blocks.Where(MatchesScope).ToList();
        var selected = SelectedBlock;
        _isReorderingVisibleBlocks = true;
        try
        {
            for (var target = 0; target < ordered.Count; target++)
            {
                var currentIndex = VisibleBlocks.IndexOf(ordered[target]);
                if (currentIndex >= 0 && currentIndex != target)
                {
                    VisibleBlocks.Move(currentIndex, target);
                }
            }

            // Moving a selected item can clear the ListBox selection during collection updates.
            SelectedBlock = selected;
        }
        finally
        {
            _isReorderingVisibleBlocks = false;
        }
    }

    /// <summary>
    /// Disables or re-enables a shared global block for the selected node only.
    /// The project-level <see cref="BirdBlockDefinition.Enabled"/> flag remains the
    /// "disable for every node" switch.
    /// </summary>
    public bool SetGlobalBlockDisabledForNode(BlockRowViewModel block, bool disabled)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (_snapshot is null || SelectedNodeName is null || !block.IsGlobal)
        {
            return false;
        }

        if (!_snapshot.NodeBlocks.TryGetValue(SelectedNodeName, out var nodeSet))
        {
            return false;
        }

        if (disabled && nodeSet.Blocks.Any(candidate =>
                candidate.Enabled &&
                string.Equals(candidate.ReplacesGlobalBlockId, block.Id, StringComparison.Ordinal)))
        {
            return false;
        }

        var contains = nodeSet.DisabledGlobalBlockIds.Contains(block.Id);
        if (disabled == contains)
        {
            return true;
        }

        if (disabled)
        {
            nodeSet.DisabledGlobalBlockIds.Add(block.Id);
        }
        else
        {
            nodeSet.DisabledGlobalBlockIds.RemoveAll(id =>
                string.Equals(id, block.Id, StringComparison.Ordinal));
        }

        _project.MarkDirty();
        RefreshRowStates();
        IsPreviewStale = true;
        PreviewStatus = "节点级全局块覆盖已修改，请重新生成预览。";
        Notify("Bird 配置块", PreviewStatus);
        return true;
    }

    /// <summary>
    /// Performs sync Global Override State.
    /// </summary>
    private void SyncGlobalOverrideState()
    {
        var block = SelectedBlock;
        var nodeSet = GetSelectedNodeSet();
        var isGlobal = block?.IsGlobal == true;
        var globallyDisabled = isGlobal && block is { Enabled: false };
        var replacedForNode = isGlobal && nodeSet is not null && block is not null &&
            nodeSet.Blocks.Any(candidate =>
                candidate.Enabled &&
                string.Equals(candidate.ReplacesGlobalBlockId, block.Id, StringComparison.Ordinal));
        var canOverride = isGlobal && nodeSet is not null && !globallyDisabled && !replacedForNode;
        var disabledForNode = canOverride &&
            nodeSet!.DisabledGlobalBlockIds.Contains(block!.Id);

        _syncingGlobalOverride = true;
        try
        {
            CanOverrideSelectedGlobal = canOverride;
            IsSelectedGlobalForNodeDisabled = disabledForNode;
            GlobalOverrideText = !isGlobal
                ? string.Empty
                : globallyDisabled
                    ? "全局块已停用；节点级覆盖不会生效。"
                    : replacedForNode
                        ? "当前节点已有替换块；节点级停用不适用。"
                        : nodeSet is null
                            ? "请选择节点以设置节点级覆盖。"
                            : disabledForNode
                                ? "当前节点已停用此全局块。"
                                : "当前节点使用此全局块。";
        }
        finally
        {
            _syncingGlobalOverride = false;
        }
    }

    /// <summary>
    /// Handles the is Selected Global For Node Disabled Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnIsSelectedGlobalForNodeDisabledChanged(bool value)
    {
        if (_syncingGlobalOverride ||
            SelectedBlock is not { IsGlobal: true } block)
        {
            return;
        }

        SetGlobalBlockDisabledForNode(block, value);
    }

    /// <summary>
    /// Gets the selected Node Set.
    /// </summary>
    /// <returns>The resulting bird Block Set, or `null` when unavailable.</returns>
    private BirdBlockSet? GetSelectedNodeSet()
    {
        if (_snapshot is null || SelectedNodeName is null)
        {
            return null;
        }

        return _snapshot.NodeBlocks.TryGetValue(SelectedNodeName, out var nodeSet) ? nodeSet : null;
    }

    /// <summary>
    /// Handles the row Edited event or notification.
    /// </summary>
    /// <param name="row">The row.</param>
    private void OnRowEdited(BlockRowViewModel row)
    {
        ApplyBlock(row);
        _project.MarkDirty();

        if (!_isAdjustingOrder)
        {
            SortBlocks();
            UpdateMoveCommands();
            RefreshRowStates();
        }

        IsPreviewStale = true;
        PreviewStatus = "配置已修改，请重新生成预览。";
        Preview.MarkStale("配置已修改，请刷新预览。");
    }

    /// <summary>
    /// Applies the block.
    /// </summary>
    /// <param name="row">The row.</param>
    private void ApplyBlock(BlockRowViewModel row)
    {
        if (_snapshot is null)
        {
            return;
        }

        BirdBlockSet? blockSet = null;
        if (row.Scope == BirdBlockScope.Global)
        {
            blockSet = _snapshot.GlobalBlocks;
        }
        else if (row.NodeName is not null && _snapshot.NodeBlocks.TryGetValue(row.NodeName, out var nodeSet))
        {
            blockSet = nodeSet;
        }

        if (blockSet is null)
        {
            return;
        }

        var index = blockSet.Blocks.FindIndex(block => string.Equals(block.Id, row.Id, StringComparison.Ordinal));
        if (index < 0)
        {
            return;
        }

        blockSet.Blocks[index] = new BirdBlockDefinition
        {
            Id = row.Id,
            Title = row.Title,
            Kind = row.Kind,
            Order = row.Order,
            Enabled = row.Enabled,
            ReplacesGlobalBlockId = row.ReplacesGlobalBlockId,
            Content = row.PeerTemplate is null ? row.Content : string.Empty,
            PeerTemplate = row.PeerTemplate
        };
    }

    /// <summary>
    /// Refreshes the row States.
    /// </summary>
    private void RefreshRowStates()
    {
        if (_snapshot is null || SelectedNodeName is null)
        {
            return;
        }

        var nodeSet = GetSelectedNodeSet();
        var disabled = new HashSet<string>(StringComparer.Ordinal);
        if (nodeSet is not null)
        {
            foreach (var blockId in nodeSet.DisabledGlobalBlockIds)
            {
                disabled.Add(blockId);
            }
        }

        var replaced = new HashSet<string>(StringComparer.Ordinal);
        if (nodeSet is not null)
        {
            foreach (var block in nodeSet.Blocks)
            {
                if (block.Enabled && block.ReplacesGlobalBlockId is not null)
                {
                    replaced.Add(block.ReplacesGlobalBlockId);
                }
            }
        }

        foreach (var row in Blocks)
        {
            var inactive = !row.Enabled;
            string state;
            if (row.IsGlobal)
            {
                var isReplaced = replaced.Contains(row.Id);
                var isDisabled = disabled.Contains(row.Id);
                if (!row.Enabled)
                {
                    state = "全局停用";
                }
                else if (isReplaced)
                {
                    state = "被节点块替换";
                }
                else if (isDisabled)
                {
                    state = "本节点停用";
                }
                else
                {
                    state = "启用";
                }

                inactive |= isReplaced || isDisabled;
                row.SetState(
                    state,
                    inactive ? 0.55 : 1.0,
                    globallyDisabled: !row.Enabled,
                    disabledForNode: isDisabled,
                    replacedForNode: isReplaced);
            }
            else
            {
                if (row.ReplacesGlobalBlockId is not null)
                {
                    state = row.Enabled
                        ? $"替换 {row.ReplacesGlobalBlockId}"
                        : $"已停用 · 替换 {row.ReplacesGlobalBlockId}";
                }
                else
                {
                    state = row.Enabled ? "启用" : "已停用";
                }

                inactive |= !row.Enabled;
                row.SetState(state, inactive ? 0.55 : 1.0);
            }
        }

        SyncGlobalOverrideState();
        BlockStateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Performs sort Blocks.
    /// </summary>
    private void SortBlocks()
    {
        var ordered = Blocks
            .OrderBy(static row => row.Order)
            .ThenBy(static row => row.IsGlobal ? 0 : 1)
            .ThenBy(static row => row.Id, StringComparer.Ordinal)
            .ToList();

        for (var target = 0; target < ordered.Count; target++)
        {
            var currentIndex = Blocks.IndexOf(ordered[target]);
            if (currentIndex != target)
            {
                Blocks.Move(currentIndex, target);
            }
        }

        SyncVisibleBlocksOrder();
    }

    /// <summary>
    /// Updates the move Commands.
    /// </summary>
    private void UpdateMoveCommands()
    {
        MoveBlockUpCommand.NotifyCanExecuteChanged();
        MoveBlockDownCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Determines whether move Up.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanMoveUp()
    {
        return SelectedBlock is not null && Blocks.IndexOf(SelectedBlock) > 0;
    }

    /// <summary>
    /// Determines whether move Down.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanMoveDown()
    {
        if (SelectedBlock is null)
        {
            return false;
        }

        var index = Blocks.IndexOf(SelectedBlock);
        return index >= 0 && index < Blocks.Count - 1;
    }

    /// <summary>
    /// Determines whether add Block.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanAddBlock()
    {
        return HasNode && SelectedTemplate is not null;
    }

    /// <summary>
    /// Performs compare Rows.
    /// </summary>
    /// <param name="left">The left.</param>
    /// <param name="right">The right.</param>
    /// <returns>The int.</returns>
    private static int CompareRows(BlockRowViewModel left, BlockRowViewModel right)
    {
        var byOrder = left.Order.CompareTo(right.Order);
        if (byOrder != 0)
        {
            return byOrder;
        }

        var byScope = (left.IsGlobal ? 0 : 1).CompareTo(right.IsGlobal ? 0 : 1);
        if (byScope != 0)
        {
            return byScope;
        }

        return string.CompareOrdinal(left.Id, right.Id);
    }

    /// <summary>
    /// Creates a block Id.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="occupied">Blocks that can appear alongside the new block in a node manifest.</param>
    /// <returns>The resulting string.</returns>
    private static string CreateBlockId(BirdBlockKind kind, IEnumerable<BirdBlockDefinition> occupied)
    {
        var prefix = kind switch
        {
            BirdBlockKind.Defines => "node.custom.defines",
            BirdBlockKind.Protocol => "node.custom.protocol",
            BirdBlockKind.Peer => "node.custom.peer",
            _ => "node.custom.raw"
        };

        return CreateUniqueBlockId(prefix, occupied);
    }

    /// <summary>Finds the existing blocks whose IDs may conflict with the destination.</summary>
    /// <param name="snapshot">The project defining the scopes.</param>
    /// <param name="nodeSet">The destination node's blocks when the destination is node-scoped.</param>
    /// <param name="global">Whether the destination is shared.</param>
    /// <returns>All blocks visible together with the destination in at least one node.</returns>
    private static IEnumerable<BirdBlockDefinition> GetOccupiedBlocks(ProjectSnapshot snapshot, BirdBlockSet nodeSet, bool global)
    {
        var nodeBlocks = global ? snapshot.NodeBlocks.Values.SelectMany(static set => set.Blocks) : nodeSet.Blocks;
        return snapshot.GlobalBlocks.Blocks.Concat(nodeBlocks);
    }

    /// <summary>Finds an available block ID, keeping the original ID whenever possible.</summary>
    /// <param name="preferred">The original ID or the prefix for a new block.</param>
    /// <param name="occupied">Blocks whose IDs would conflict with this block.</param>
    /// <returns>An identifier valid in the destination scope.</returns>
    private static string CreateUniqueBlockId(string preferred, IEnumerable<BirdBlockDefinition> occupied)
    {
        const int MaxBlockIdLength = 64;
        var existing = occupied.Select(static block => block.Id).ToHashSet(StringComparer.Ordinal);
        var candidate = preferred;
        for (var number = 2; existing.Contains(candidate); number++)
        {
            var suffix = "." + number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            candidate = preferred[..Math.Min(preferred.Length, MaxBlockIdLength - suffix.Length)] + suffix;
        }

        return candidate;
    }

    /// <summary>
    /// Handles the editor Saved event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnEditorSaved(object? sender, EventArgs e)
    {
        BuildPreview();
        ProjectSaved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Builds the preview.
    /// </summary>
    private void BuildPreview()
    {
        Preview.Refresh();
        if (_snapshot is null || SelectedNodeName is null)
        {
            PreviewText = "尚未加载项目或未选择节点。";
            PreviewHash = "—";
            PreviewStatus = "没有可预览的配置";
            SetWarnings([]);
            IsPreviewStale = false;
            return;
        }

        try
        {
            var nodeSet = GetSelectedNodeSet();
            if (nodeSet is null)
            {
                PreviewText = "未找到所选节点的配置块。";
                PreviewHash = "—";
                PreviewStatus = "没有可预览的配置";
                SetWarnings([]);
                IsPreviewStale = false;
                return;
            }

            var nodeName = SelectedNodeName;
            var variables = _snapshot.Nodes.TryGetValue(nodeName, out var nodeConfiguration)
                ? BirdVariableRenderer.BuildValues(nodeConfiguration)
                : BirdVariableRenderer.BuildValues(new NodeConfiguration { Name = nodeName });
            var descriptors = new List<BirdBlockDescriptor>();
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            AddBlockDescriptors(_snapshot, nodeName, _snapshot.GlobalBlocks.Blocks, BirdBlockScope.Global, descriptors, blobs, variables);
            AddBlockDescriptors(_snapshot, nodeName, nodeSet.Blocks, BirdBlockScope.Node, descriptors, blobs, variables);

            var assets = new List<BirdAssetDescriptor>();
            foreach (var asset in _snapshot.Assets)
            {
                var bytes = Encoding.UTF8.GetBytes(asset.Content);
                var hash = ContentHash.Sha256Hex(bytes);
                blobs[hash] = bytes;
                assets.Add(new BirdAssetDescriptor
                {
                    Id = asset.Id,
                    Path = asset.Path,
                    Sha256 = hash,
                    Size = bytes.LongLength
                });
            }

            var generated = BirdConfigGenerator.Generate(
                nodeName,
                string.IsNullOrWhiteSpace(_settings.BirdRoot) ? AppSettings.DefaultBirdRoot : _settings.BirdRoot,
                "bird.conf",
                descriptors,
                nodeSet.DisabledGlobalBlockIds,
                assets,
                blobs);

            PreviewText = generated.BirdConf;
            PreviewHash = generated.BirdConfHash;
            PreviewStatus = $"已生成 {nodeName}/bird.conf · {generated.MergedBlocks.Count} 个块 · {generated.Files.Count} 个文件";
            SetWarnings(generated.Warnings);
            IsPreviewStale = false;
        }
        catch (Exception ex)
        {
            PreviewText = "生成预览失败：" + Environment.NewLine + ex.Message;
            PreviewHash = "—";
            PreviewStatus = "预览生成失败";
            SetWarnings([]);
            IsPreviewStale = false;
        }
    }

    /// <summary>
    /// Sets the warnings.
    /// </summary>
    /// <param name="warnings">The warnings.</param>
    private void SetWarnings(List<string> warnings)
    {
        PreviewWarnings = warnings.Count == 0 ? string.Empty : string.Join(Environment.NewLine, warnings);
        HasPreviewWarnings = warnings.Count > 0;
    }

    /// <summary>
    /// Builds the preview Result.
    /// </summary>
    /// <returns>The resulting bird Preview Result.</returns>
    private BirdPreviewResult BuildPreviewResult()
    {
        if (_snapshot is null || SelectedNodeName is null)
        {
            return new BirdPreviewResult
            {
                Success = false,
                ErrorMessage = "尚未加载项目或未选择节点。"
            };
        }

        _snapshot.Nodes.TryGetValue(SelectedNodeName, out var node);
        return BirdPreviewBuilder.Build(new BirdPreviewRequest
        {
            Snapshot = _snapshot,
            NodeName = SelectedNodeName,
            Node = node,
            BirdRoot = string.IsNullOrWhiteSpace(_settings.BirdRoot)
                ? AppSettings.DefaultBirdRoot
                : _settings.BirdRoot
        });
    }

    /// <summary>
    /// Adds the block Descriptors.
    /// </summary>
    /// <param name="snapshot">The desktop project.</param>
    /// <param name="nodeName">The target node.</param>
    /// <param name="blocks">The blocks.</param>
    /// <param name="scope">The scope.</param>
    /// <param name="descriptors">The descriptors.</param>
    /// <param name="blobs">The blobs.</param>
    /// <param name="variables">The variables.</param>
    /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
    private static void AddBlockDescriptors(
        ProjectSnapshot snapshot,
        string nodeName,
        IEnumerable<BirdBlockDefinition> blocks,
        BirdBlockScope scope,
        List<BirdBlockDescriptor> descriptors,
        Dictionary<string, byte[]> blobs,
        IReadOnlyDictionary<string, string> variables)
    {
        foreach (var block in blocks)
        {
            var rendered = PeerTemplates.RenderBlock(snapshot, nodeName, block, variables);
            if (!rendered.Success)
            {
                var detail = string.Join("；", rendered.Issues.Select(static issue => issue.Message));
                throw new InvalidOperationException($"配置块“{block.Id}”渲染失败：{detail}");
            }

            var bytes = Encoding.UTF8.GetBytes(rendered.Text);
            var hash = ContentHash.Sha256Hex(bytes);
            blobs[hash] = bytes;
            descriptors.Add(new BirdBlockDescriptor
            {
                Id = block.Id,
                Scope = scope,
                Kind = block.Kind,
                Order = block.Order,
                Enabled = block.Enabled,
                ReplacesGlobalBlockId = block.ReplacesGlobalBlockId,
                Sha256 = hash,
                Size = bytes.LongLength
            });
        }
    }
}
