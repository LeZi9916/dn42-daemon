using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// View model that manages fleet state and user interactions.
    /// </summary>
    public sealed partial class FleetViewModel : ObservableObject, IDisposable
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

        /// <summary>
        /// Backing field for the selected Node observable property.
        /// </summary>
        [ObservableProperty]
        private NodeItemViewModel? _selectedNode;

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
            Connection = new FleetConnectionViewModel(project, connection, profiles, settings);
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
        public void UpdateViewport(double width)
        {
            if (double.IsNaN(width) || double.IsInfinity(width) || width <= 0)
            {
                return;
            }

            _viewportWidth = width;
            var compact = width < RequiredTwoColumnWidth;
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
            var previousName = SelectedNode?.Name;
            SelectedNode = null;
            Nodes.Clear();

            if (snapshot is null)
            {
                Summary = "尚未加载项目。";
                AddNodeCommand.NotifyCanExecuteChanged();
                EditNodeCommand.NotifyCanExecuteChanged();
                DeleteNodeCommand.NotifyCanExecuteChanged();
                return;
            }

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
                    DescribeEndpoint(nodeName, configuration)));
            }

            SelectedNode = Nodes.FirstOrDefault(node => string.Equals(node.Name, previousName, StringComparison.Ordinal)) ?? Nodes.FirstOrDefault();
            Connection.Load(SelectedNode);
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
        /// Endpoint shown in the node list. The node's own connection settings win; a legacy
        /// <c>connections.json</c> profile is used while the project has not migrated to node.json.
        /// </summary>
        private string DescribeEndpoint(string nodeName, NodeConfiguration configuration)
        {
            if (configuration.Connection is not null)
            {
                return NodeEndpoint.Describe(configuration.Connection);
            }

            var legacy = _profiles.Find(nodeName);
            return legacy is null ? NodeEndpoint.NotConfigured : NodeEndpoint.Describe(legacy);
        }

        /// <summary>
        /// Adds the custom Column.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanAddCustomColumnCommand))]
        private void AddCustomColumn()
        {
            if (!CanAddCustomColumn)
            {
                Summary = $"自定义列不能超过 {NodeListColumnSetting.MaxCustomColumns} 个。";
                return;
            }

            var sequence = Columns.Count(static column => column.IsCustom) + 1;
            var column = NodeListColumnViewModel.CreateCustom(sequence);
            WireColumn(column);
            Columns.Add(column);
            RefreshColumnLayout();
            Summary = "已添加自定义列；设置列名与模板后即可显示节点数据。";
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
            Summary = "已恢复默认列布局。";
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
                Summary = ColumnsSummary + " · 列布局已保存到设置。";
            }
            catch (Exception exception)
            {
                Summary = "保存列布局失败：" + exception.Message;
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
            editor.Load(null, null, null, _settings, _project.Snapshot);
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
                Summary = $"{Nodes.Count} 个节点 · 已新增 {node.Name}；请在“节点变量”页补全身份变量（OWNIP、INTAS 等）。";
            }
            catch (Exception ex)
            {
                Summary = "新增节点失败：" + ex.Message;
            }
        }

        /// <summary>
        /// Performs edit Node Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand(CanExecute = nameof(CanEditNode))]
        private async Task EditNodeAsync()
        {
            if (SelectedNode is null || _project.Snapshot is null ||
                !_project.Snapshot.Nodes.TryGetValue(SelectedNode.Name, out var existing))
            {
                return;
            }

            var editor = new NodeEditorViewModel
            {
                IsNodeNameTaken = name => _project.Snapshot?.Nodes.ContainsKey(name) == true
            };
            editor.Load(
                existing,
                existing.Identity,
                existing.Connection,
                _settings,
                _project.Snapshot,
                _profiles.Find(existing.Name));
            var result = await _nodeEditor.ShowAsync(editor);
            if (result is null)
            {
                return;
            }

            try
            {
                _project.UpdateNode(result.Configuration);
                Load(_project.Snapshot);
                SelectedNode = Nodes.FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, result.Configuration.Name, StringComparison.Ordinal));
                Summary = $"{Nodes.Count} 个节点 · 已更新 {result.Configuration.Name}";
            }
            catch (Exception ex)
            {
                Summary = "更新节点失败：" + ex.Message;
            }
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
                Summary = $"{Nodes.Count} 个节点 · 已删除 {node.Name}";
            }
            catch (Exception ex)
            {
                Summary = "删除节点失败：" + ex.Message;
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
                Summary = string.IsNullOrWhiteSpace(Connection.ErrorText)
                    ? "该节点连接配置不完整，请先编辑节点。"
                    : Connection.ErrorText;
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

        /// <summary>
        /// Handles the selected Node Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnSelectedNodeChanged(NodeItemViewModel? value)
        {
            OnPropertyChanged(nameof(HasSelection));
            Connection.Load(value);
            DeleteNodeCommand.NotifyCanExecuteChanged();
        }
    }
}
