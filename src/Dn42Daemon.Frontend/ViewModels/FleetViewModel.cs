using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// View model that manages fleet state and user interactions.
/// </summary>
public sealed partial class FleetViewModel : WorkspaceViewModel, IDisposable
{
    /// <summary>
    /// Defines the detail Panel Gap constant.
    /// </summary>
    private const double DetailPanelGap = 16;

    /// <summary>Horizontal padding of one row (Border Padding="16,9" on both sides).</summary>
    private const double RowHorizontalPadding = 32;

    /// <summary>
    /// Backing field that stores the project.
    /// </summary>
    private readonly IProjectService _project;
    /// <summary>
    /// Backing field that stores the connection.
    /// </summary>
    private readonly IConnectionService _connection;
    /// <summary>
    /// Backing field that stores the dialogs.
    /// </summary>
    private readonly IDialogService _dialogs;
    /// <summary>
    /// Backing field that stores the profiles.
    /// </summary>
    private readonly ConnectionProfileStore _profiles;
    /// <summary>
    /// Backing field that stores the settings.
    /// </summary>
    private readonly AppSettings _settings;
    /// <summary>
    /// Backing field that stores the node Editor.
    /// </summary>
    private readonly INodeEditorService _nodeEditor;
    /// <summary>
    /// Backing field that stores the disposed.
    /// </summary>
    private bool _disposed;
    /// <summary>
    /// Backing field that stores the syncing Columns.
    /// </summary>
    private bool _syncingColumns;
    /// <summary>
    /// Backing field that stores the is Compact.
    /// </summary>
    private bool _isCompact;
    /// <summary>
    /// Backing field that stores the viewport Width.
    /// </summary>
    private double _viewportWidth = double.NaN;

    /// <summary>Tracks the selected fleet row.</summary>
    private NodeItemViewModel? _selectedNode;

    /// <summary>Suppresses selection resets sent by the table during a node list rebuild.</summary>
    private bool _rebuildingNodes;

    /// <summary>
    /// Backing field for the summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _summary = "尚未加载项目。";

    /// <summary>
    /// Width of the node name column. Resizable by dragging the divider after the "节点" header and
    /// persisted in the application settings.
    /// </summary>
    [ObservableProperty]
    private double _nameColumnWidth = NodeListColumnViewModel.DefaultNameColumnWidth;

    /// <summary>True while the identity panel on the right is shown.</summary>
    [ObservableProperty]
    private bool _isDetailVisible = true;

    /// <summary>True when the table needs more width than the viewport currently offers.</summary>
    [ObservableProperty]
    private bool _isTableOverflowing;

    /// <summary>
    /// Initializes a new instance of the FleetViewModel class.
    /// </summary>
    /// <param name="project">The project to use.</param>
    /// <param name="connection">The connection.</param>
    /// <param name="profiles">The profiles.</param>
    /// <param name="settings">The settings.</param>
    /// <param name="nodeEditor">The node Editor.</param>
    /// <param name="dialogs">The dialogs.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public FleetViewModel(
        IProjectService project,
        IConnectionService connection,
        ConnectionProfileStore profiles,
        AppSettings settings,
        INodeEditorService nodeEditor,
        IDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(nodeEditor);
        ArgumentNullException.ThrowIfNull(dialogs);

        _project = project;
        _connection = connection;
        _dialogs = dialogs;
        _profiles = profiles;
        _settings = settings;
        _nodeEditor = nodeEditor;
        Connection = new FleetConnectionViewModel(connection, profiles, dialogs);
        _project.NodesChanged += OnNodesChanged;
        _connection.ConnectionChanged += OnConnectionChanged;
        LoadColumnLayout();
    }

    /// <summary>
    /// Gets or sets the connection.
    /// </summary>
    public FleetConnectionViewModel Connection { get; }

    /// <summary>Configurable columns of the node list, including hidden ones.</summary>
    public ObservableCollection<NodeListColumnViewModel> Columns { get; } = [];

    /// <summary>Visible columns in table order; the node name and action columns are not part of it.</summary>
    public ObservableCollection<NodeListColumnViewModel> VisibleColumns { get; } = [];

    /// <summary>Only the custom columns, used by the column settings flyout.</summary>
    public ObservableCollection<NodeListColumnViewModel> CustomColumns { get; } = [];

    /// <summary>
    /// Releases the resources used by the object.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _project.NodesChanged -= OnNodesChanged;
        _connection.ConnectionChanged -= OnConnectionChanged;
        Connection.Dispose();
    }

    /// <summary>
    /// Gets or sets the nodes.
    /// </summary>
    public ObservableCollection<NodeItemViewModel> Nodes { get; } = [];

    /// <summary>Gets or sets the selected node and updates the active connection.</summary>
    public NodeItemViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (_rebuildingNodes || ReferenceEquals(_selectedNode, value))
            {
                return;
            }

            OnPropertyChanging();
            _selectedNode = value;
            OnPropertyChanged(nameof(HasSelection));
            Connection.Load(value);
            DeleteNodeCommand.NotifyCanExecuteChanged();
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// Gets a value indicating whether selection is available.
    /// </summary>
    public bool HasSelection => SelectedNode is not null;

    /// <summary>
    /// Gets a value indicating whether custom Columns is available.
    /// </summary>
    public bool HasCustomColumns => Columns.Any(static column => column.IsCustom);

    /// <summary>
    /// Gets a value indicating whether add Custom Column is allowed.
    /// </summary>
    public bool CanAddCustomColumn =>
        Columns.Count(static column => column.IsCustom) < NodeListColumnSetting.MaxCustomColumns;

    /// <summary>
    /// Gets or sets the columns Summary.
    /// </summary>
    public string ColumnsSummary =>
        $"{VisibleColumns.Count} 列可见 · {Columns.Count(static column => column.IsCustom)} 个自定义列";

    /// <summary>
    /// Width the table (name + visible columns + actions + padding) needs. The table is placed in a
    /// horizontal ScrollViewer with this minimum width so narrow windows scroll instead of
    /// crushing the node name or clipping columns.
    /// </summary>
    public double TableContentWidth => Math.Ceiling(
        NameColumnWidth
        + VisibleColumns.Sum(static column => column.Width)
        + NodeListColumnViewModel.ActionsColumnWidth
        + RowHorizontalPadding);

    /// <summary>
    /// Gets or sets the table Hint Text.
    /// </summary>
    public string TableHintText
    {
        get
        {
            var hint = ColumnsSummary + " · 拖动表头分隔线调整列宽";
            if (IsTableOverflowing)
            {
                hint += " · 表格可横向滚动";
            }

            if (!IsDetailVisible)
            {
                hint += " · 身份详情已收起";
            }

            return hint;
        }
    }

    /// <summary>
    /// Gets or sets the detail Toggle Text.
    /// </summary>
    public string DetailToggleText => IsDetailVisible ? "收起详情" : "身份详情";

    /// <summary>
    /// Gets or sets the detail Toggle Hint.
    /// </summary>
    public string DetailToggleHint => IsDetailVisible
        ? "收起右侧的身份与连接详情，给节点清单更多宽度"
        : "展开右侧的身份与连接详情";

    /// <summary>Width reserved by the identity panel; bound by the view so both stay in sync.</summary>
    public double DetailPanelWidth { get; } = 380;

    /// <summary>Viewport width needed to show the table and the identity panel side by side.</summary>
    public double RequiredTwoColumnWidth => TableContentWidth + DetailPanelGap + DetailPanelWidth + 8;

    /// <summary>Width left for the table after the identity panel (when shown) takes its share.</summary>
    private double TableViewportWidth => double.IsNaN(_viewportWidth)
        ? double.NaN
        : _viewportWidth - (IsDetailVisible ? DetailPanelWidth + DetailPanelGap : 0);

    /// <summary>
    /// Called by the view on every size change. Collapses the identity panel when the table plus the
    /// panel no longer fit (and restores it when the window grows again), then refreshes the
    /// overflow hint.
    /// </summary>
    /// <param name="width">The available fleet workspace width.</param>
    /// <param name="compactWindow">Whether the main window is using its compact layout.</param>
    public void UpdateViewport(double width, bool compactWindow = false)
    {
        if (double.IsNaN(width) || double.IsInfinity(width) || width <= 0)
        {
            return;
        }

        _viewportWidth = width;
        var compact = compactWindow || width < RequiredTwoColumnWidth;
        if (compact != _isCompact)
        {
            _isCompact = compact;
            IsDetailVisible = !compact;
        }

        UpdateOverflowState();
    }

    /// <summary>Persists the current column widths and the name column width (called after a drag).</summary>
    public void PersistColumnLayout()
    {
        SyncColumnSettings();
        try
        {
            _settings.Save();
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Clamps and applies a new node name column width (used by the drag handle).</summary>
    public void SetNameColumnWidth(double width)
    {
        NameColumnWidth = NodeListColumnViewModel.ClampNameWidth(width);
    }

    /// <summary>
    /// Performs toggle Details.
    /// </summary>
    [RelayCommand]
    private void ToggleDetails()
    {
        IsDetailVisible = !IsDetailVisible;
    }

    /// <summary>
    /// Handles the name Column Width Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnNameColumnWidthChanged(double value)
    {
        var clamped = NodeListColumnViewModel.ClampNameWidth(value);
        if (Math.Abs(clamped - value) > 0.01)
        {
            // Re-enter with the clamped value; the second pass takes the normal branch.
            NameColumnWidth = clamped;
            return;
        }

        foreach (var node in Nodes)
        {
            node.NameColumnWidth = clamped;
        }

        SyncColumnSettings();
        OnPropertyChanged(nameof(TableContentWidth));
        OnPropertyChanged(nameof(TableHintText));
        UpdateOverflowState();
    }

    /// <summary>
    /// Handles the is Detail Visible Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnIsDetailVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(DetailToggleText));
        OnPropertyChanged(nameof(DetailToggleHint));
        OnPropertyChanged(nameof(TableHintText));
        UpdateOverflowState();
    }

    /// <summary>
    /// Updates the overflow State.
    /// </summary>
    private void UpdateOverflowState()
    {
        var viewport = TableViewportWidth;
        if (double.IsNaN(viewport) || viewport <= 0)
        {
            return;
        }

        var overflowing = TableContentWidth > viewport - 8;
        if (overflowing != IsTableOverflowing)
        {
            IsTableOverflowing = overflowing;
        }

        OnPropertyChanged(nameof(TableHintText));
    }

    /// <summary>
    /// Loads the the value.
    /// </summary>
    /// <param name="snapshot">The optional snapshot.</param>
    public void Load(ProjectSnapshot? snapshot)
    {
        if (snapshot is null)
        {
            SelectedNode = null;
            Nodes.Clear();
            Summary = "尚未加载项目。";
            AddNodeCommand.NotifyCanExecuteChanged();
            EditNodeCommand.NotifyCanExecuteChanged();
            DeleteNodeCommand.NotifyCanExecuteChanged();
            return;
        }

        var previousName = SelectedNode?.Name;
        _rebuildingNodes = true;
        try
        {
            Nodes.Clear();
            foreach (var nodeName in snapshot.Project.Nodes)
            {
                if (!snapshot.Nodes.TryGetValue(nodeName, out var configuration))
                {
                    continue;
                }

                var identity = configuration.Identity ?? new NodeIdentity();
                var nodeBlockCount = 0;
                var protocolCount = 0;
                if (snapshot.NodeBlocks.TryGetValue(nodeName, out var nodeBlocks))
                {
                    nodeBlockCount = nodeBlocks.Blocks.Count;
                    protocolCount = nodeBlocks.Blocks.Count(static block => block.Kind == BirdBlockKind.Protocol);
                }

                Nodes.Add(new NodeItemViewModel(
                    nodeName,
                    configuration,
                    identity,
                    nodeBlockCount,
                    protocolCount,
                    snapshot.GlobalBlocks.Blocks.Count,
                    _connection.IsNodeConnected(nodeName),
                    ConnectNodeAsync,
                    DisconnectNodeAsync,
                    DescribeEndpoint(nodeName)));
            }
        }
        finally
        {
            _rebuildingNodes = false;
        }

        SelectedNode = Nodes.FirstOrDefault(node => string.Equals(node.Name, previousName, StringComparison.Ordinal)) ?? Nodes.FirstOrDefault();
        ApplyColumnsToNodes();
        RefreshNodeConnectionStates();
        Summary = $"{Nodes.Count} 个节点 · {snapshot.GlobalBlocks.Blocks.Count} 个全局块 · {snapshot.Assets.Count} 个资产";
        AddNodeCommand.NotifyCanExecuteChanged();
        EditNodeCommand.NotifyCanExecuteChanged();
        DeleteNodeCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Refreshes the the value.
    /// </summary>
    [RelayCommand]
    private void Refresh()
    {
        Load(_project.Snapshot);
    }

    /// <summary>
    /// Describes the selected project's locally enrolled SSH endpoint.
    /// </summary>
    /// <param name="nodeName">The project node name.</param>
    /// <returns>The SSH endpoint, or an unconfigured label.</returns>
    private string DescribeEndpoint(string nodeName)
    {
        return _profiles.Find(nodeName) is { } profile ? NodeEndpoint.Describe(profile) : NodeEndpoint.NotConfigured;
    }

    /// <summary>
    /// Adds the custom Column.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanAddCustomColumnCommand))]
    private void AddCustomColumn()
    {
        if (!CanAddCustomColumn)
        {
            Notify("节点集群", $"自定义列不能超过 {NodeListColumnSetting.MaxCustomColumns} 个。", NotificationSeverity.Error);
            return;
        }

        var sequence = Columns.Count(static column => column.IsCustom) + 1;
        var column = NodeListColumnViewModel.CreateCustom(sequence);
        WireColumn(column);
        Columns.Add(column);
        RefreshColumnLayout();
        Notify("节点集群", "已添加自定义列；设置列名与模板后即可显示节点数据。");
    }

    /// <summary>
    /// Removes the custom Column.
    /// </summary>
    /// <param name="column">The optional column.</param>
    [RelayCommand]
    private void RemoveCustomColumn(NodeListColumnViewModel? column)
    {
        if (column is null || !column.IsCustom)
        {
            return;
        }

        UnwireColumn(column);
        Columns.Remove(column);
        RefreshColumnLayout();
    }

    /// <summary>
    /// Resets the columns.
    /// </summary>
    [RelayCommand]
    private void ResetColumns()
    {
        NameColumnWidth = NodeListColumnViewModel.DefaultNameColumnWidth;
        LoadColumnLayoutCore(NodeListColumnViewModel.CreateLayout(null));
        Notify("节点集群", "已恢复默认列布局。");
    }

    /// <summary>
    /// Saves the column Layout.
    /// </summary>
    [RelayCommand]
    private void SaveColumnLayout()
    {
        SyncColumnSettings();
        try
        {
            _settings.Save();
            Notify("节点集群", ColumnsSummary + " · 列布局已保存到设置。");
        }
        catch (Exception exception)
        {
            Notify("节点集群", "保存列布局失败：" + exception.Message, NotificationSeverity.Error);
        }
    }

    /// <summary>
    /// Loads the column Layout.
    /// </summary>
    private void LoadColumnLayout()
    {
        NameColumnWidth = NodeListColumnViewModel.ClampNameWidth(_settings.NodeListNameColumnWidth);
        LoadColumnLayoutCore(NodeListColumnViewModel.CreateLayout(_settings.NodeListColumns));
    }

    /// <summary>
    /// Loads the column Layout Core.
    /// </summary>
    /// <param name="columns">The columns.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    private void LoadColumnLayoutCore(IReadOnlyList<NodeListColumnViewModel> columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        foreach (var column in Columns)
        {
            UnwireColumn(column);
        }

        Columns.Clear();
        foreach (var column in columns)
        {
            WireColumn(column);
            Columns.Add(column);
        }

        RefreshColumnLayout();
    }

    /// <summary>
    /// Performs wire Column.
    /// </summary>
    /// <param name="column">The column.</param>
    private void WireColumn(NodeListColumnViewModel column)
    {
        column.PropertyChanged += OnColumnPropertyChanged;
        column.RemoveRequested += OnColumnRemoveRequested;
    }

    /// <summary>
    /// Performs unwire Column.
    /// </summary>
    /// <param name="column">The column.</param>
    private void UnwireColumn(NodeListColumnViewModel column)
    {
        column.PropertyChanged -= OnColumnPropertyChanged;
        column.RemoveRequested -= OnColumnRemoveRequested;
    }

    /// <summary>
    /// Handles the column Remove Requested event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnColumnRemoveRequested(object? sender, EventArgs e)
    {
        if (sender is NodeListColumnViewModel column)
        {
            RemoveCustomColumn(column);
        }
    }

    /// <summary>
    /// Handles the column Property Changed event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnColumnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_syncingColumns)
        {
            return;
        }

        if (e.PropertyName is nameof(NodeListColumnViewModel.Width))
        {
            // Width changes come from a drag or the settings box: rows bind the column object
            // directly, so only persistence and the overflow hint need updating.
            SyncColumnSettings();
            OnPropertyChanged(nameof(TableContentWidth));
            UpdateOverflowState();
            return;
        }

        if (e.PropertyName is nameof(NodeListColumnViewModel.IsVisible)
            or nameof(NodeListColumnViewModel.Header)
            or nameof(NodeListColumnViewModel.Template))
        {
            RefreshColumnLayout();
        }
    }

    /// <summary>
    /// Refreshes the column Layout.
    /// </summary>
    private void RefreshColumnLayout()
    {
        _syncingColumns = true;
        try
        {
            VisibleColumns.Clear();
            foreach (var column in Columns.Where(static column => column.IsVisible))
            {
                VisibleColumns.Add(column);
            }

            CustomColumns.Clear();
            foreach (var column in Columns.Where(static column => column.IsCustom))
            {
                CustomColumns.Add(column);
            }

            ApplyColumnsToNodes();
            SyncColumnSettings();
            OnPropertyChanged(nameof(HasCustomColumns));
            OnPropertyChanged(nameof(CanAddCustomColumn));
            OnPropertyChanged(nameof(ColumnsSummary));
            OnPropertyChanged(nameof(TableContentWidth));
            OnPropertyChanged(nameof(TableHintText));
            OnPropertyChanged(nameof(RequiredTwoColumnWidth));
            UpdateViewport(_viewportWidth);
            AddCustomColumnCommand.NotifyCanExecuteChanged();
        }
        finally
        {
            _syncingColumns = false;
        }
    }

    /// <summary>
    /// Applies the columns To Nodes.
    /// </summary>
    private void ApplyColumnsToNodes()
    {
        var visible = VisibleColumns.ToList();
        foreach (var node in Nodes)
        {
            node.ApplyColumns(visible);
            node.NameColumnWidth = NameColumnWidth;
        }
    }

    /// <summary>
    /// Performs sync Column Settings.
    /// </summary>
    private void SyncColumnSettings()
    {
        _settings.NodeListColumns = Columns.Select(static column => column.ToSetting()).ToList();
        _settings.NodeListNameColumnWidth = NameColumnWidth;
    }

    /// <summary>
    /// Adds the node Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanEditNode))]
    private async Task AddNodeAsync()
    {
        var editor = new NodeEditorViewModel
        {
            IsNodeNameTaken = name => _project.Snapshot?.Nodes.ContainsKey(name) == true
        };
        editor.Load(null, null, _project.Snapshot, _settings.BirdRoot);
        var result = await _nodeEditor.ShowAsync(editor);
        if (result is null)
        {
            return;
        }

        try
        {
            var node = _project.AddNode(result.Configuration);
            Load(_project.Snapshot);
            SelectedNode = Nodes.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, node.Name, StringComparison.Ordinal));
            Notify("节点集群", $"{Nodes.Count} 个节点 · 已新增 {node.Name}；请在“节点变量”页补全身份变量（OWNIP、INTAS 等）。");
        }
        catch (Exception ex)
        {
            Notify("节点集群", "新增节点失败：" + ex.Message, NotificationSeverity.Error);
        }
    }

    /// <summary>
    /// Performs edit Node Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanEditNode))]
    private async Task EditNodeAsync()
    {
        if (SelectedNode is null || _project.Snapshot is not { } snapshot ||
            !snapshot.Nodes.TryGetValue(SelectedNode.Name, out var existing))
        {
            return;
        }

        var scope = _profiles.StorePath;
        var enrolled = _profiles.Find(existing.Name);
        var editor = new NodeEditorViewModel
        {
            IsNodeNameTaken = name => _project.Snapshot?.Nodes.ContainsKey(name) == true,
            CommitEditAsync = async (edit, profile) =>
            {
                if (!ReferenceEquals(snapshot, _project.Snapshot) ||
                    !string.Equals(scope, _profiles.StorePath, StringComparison.Ordinal) ||
                    !snapshot.Nodes.TryGetValue(existing.Name, out var current) || !ReferenceEquals(existing, current))
                {
                    throw new InvalidOperationException("项目中的节点已变更，请重新打开编辑窗口。");
                }

                _project.UpdateNode(edit.Configuration, () =>
                {
                    if (profile is null)
                    {
                        return;
                    }

                    if (_profiles.Find(existing.Name) != enrolled)
                    {
                        throw new InvalidOperationException("本机 SSH 配置已变更，请重新打开编辑窗口。");
                    }

                    _profiles.SaveProfile(profile);
                    Trace.TraceInformation("Updated a locally enrolled SSH profile.");
                });

                if (profile is not null)
                {
                    Connection.Load(SelectedNode);
                    try
                    {
                        await _connection.DisconnectAsync(existing.Name);
                    }
                    catch (Exception exception)
                    {
                        Trace.TraceError("Failed to close the old SSH session after saving its profile: {0}.", exception.GetType().Name);
                        Notify("SSH 连接", $"已保存 {existing.Name} 的配置，但关闭旧会话时发生错误。", NotificationSeverity.Warning);
                    }
                }
            }
        };
        editor.Load(existing, existing.Identity, snapshot, _settings.BirdRoot, enrolled);
        var result = await _nodeEditor.ShowAsync(editor);
        if (result is null)
        {
            return;
        }

        Load(_project.Snapshot);
        SelectedNode = Nodes.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, result.Configuration.Name, StringComparison.Ordinal));
        Notify("节点集群", $"{Nodes.Count} 个节点 · 已保存 {result.Configuration.Name} 的设置");
    }

    /// <summary>
    /// Performs delete Node Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanDeleteNode))]
    private async Task DeleteNodeAsync()
    {
        var node = SelectedNode;
        if (node is null || _project.Snapshot is null)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            "删除节点",
            $"确定删除节点“{node.Name}”吗？\n\n" +
            "该操作会移除节点身份、配置块与连接设置；保存项目后会同时删除磁盘上的节点目录。",
            "删除节点",
            "取消");
        if (!confirmed)
        {
            return;
        }

        try
        {
            if (_connection.IsNodeConnected(node.Name))
            {
                await _connection.DisconnectAsync(node.Name);
            }

            _project.DeleteNode(node.Name);
            Load(_project.Snapshot);
            SelectedNode = Nodes.FirstOrDefault();
            Notify("节点集群", $"{Nodes.Count} 个节点 · 已删除 {node.Name}");
        }
        catch (Exception ex)
        {
            Notify("节点集群", "删除节点失败：" + ex.Message, NotificationSeverity.Error);
        }
    }

    /// <summary>
    /// Determines whether edit Node.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanEditNode()
    {
        return _project.IsLoaded;
    }

    /// <summary>
    /// Determines whether add Custom Column Command.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanAddCustomColumnCommand()
    {
        return CanAddCustomColumn;
    }

    /// <summary>
    /// Determines whether delete Node.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanDeleteNode()
    {
        return _project.IsLoaded && SelectedNode is not null && Nodes.Count > 1;
    }

    /// <summary>
    /// Performs connect Node Async.
    /// </summary>
    /// <param name="node">The node to process.</param>
    /// <returns>The task.</returns>
    private async Task ConnectNodeAsync(NodeItemViewModel node)
    {
        SelectedNode = node;
        if (!Connection.CanConnect)
        {
            Notify("SSH 连接", $"请在“编辑节点”中补全 {node.Name} 的 SSH 配置。", NotificationSeverity.Warning);
            return;
        }

        await Connection.ConnectCommand.ExecuteAsync(null);
    }

    /// <summary>
    /// Performs disconnect Node Async.
    /// </summary>
    /// <param name="node">The node to process.</param>
    /// <returns>The task.</returns>
    private async Task DisconnectNodeAsync(NodeItemViewModel node)
    {
        SelectedNode = node;
        if (Connection.DisconnectCommand.CanExecute(null))
        {
            await Connection.DisconnectCommand.ExecuteAsync(null);
        }
    }

    /// <summary>
    /// Handles the nodes Changed event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnNodesChanged(object? sender, EventArgs e)
    {
        Load(_project.Snapshot);
    }

    /// <summary>
    /// Handles the connection Changed event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnConnectionChanged(object? sender, EventArgs e)
    {
        RefreshNodeConnectionStates();
        DeleteNodeCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Refreshes the node Connection States.
    /// </summary>
    private void RefreshNodeConnectionStates()
    {
        foreach (var node in Nodes)
        {
            node.IsConnected = _connection.IsNodeConnected(node.Name);
        }
    }
}
