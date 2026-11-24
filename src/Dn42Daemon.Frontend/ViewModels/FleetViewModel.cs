using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Linq;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class FleetViewModel : ObservableObject, IDisposable
    {
        private readonly IProjectService _project;
        private readonly IConnectionService _connection;
        private readonly IDialogService _dialogs;
        private readonly ConnectionProfileStore _profiles;
        private readonly AppSettings _settings;
        private readonly INodeEditorService _nodeEditor;
        private bool _disposed;

        [ObservableProperty]
        private NodeItemViewModel? _selectedNode;

        [ObservableProperty]
        private string _summary = "尚未加载项目。";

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
        }

        public FleetConnectionViewModel Connection { get; }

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

        public ObservableCollection<NodeItemViewModel> Nodes { get; } = [];

        public bool HasSelection => SelectedNode is not null;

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
                    DisconnectNodeAsync));
            }

            SelectedNode = Nodes.FirstOrDefault(node => string.Equals(node.Name, previousName, StringComparison.Ordinal)) ?? Nodes.FirstOrDefault();
            Connection.Load(SelectedNode);
            RefreshNodeConnectionStates();
            Summary = $"{Nodes.Count} 个节点 · {snapshot.GlobalBlocks.Blocks.Count} 个全局块 · {snapshot.Assets.Count} 个资产";
            AddNodeCommand.NotifyCanExecuteChanged();
            EditNodeCommand.NotifyCanExecuteChanged();
            DeleteNodeCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand]
        private void Refresh()
        {
            Load(_project.Snapshot);
        }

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
                Summary = $"{Nodes.Count} 个节点 · 已新增 {node.Name}";
            }
            catch (Exception ex)
            {
                Summary = "新增节点失败：" + ex.Message;
            }
        }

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

        private bool CanEditNode()
        {
            return _project.IsLoaded;
        }

        private bool CanDeleteNode()
        {
            return _project.IsLoaded && SelectedNode is not null && Nodes.Count > 1;
        }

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

        private async Task DisconnectNodeAsync(NodeItemViewModel node)
        {
            SelectedNode = node;
            if (Connection.DisconnectCommand.CanExecute(null))
            {
                await Connection.DisconnectCommand.ExecuteAsync(null);
            }
        }

        private void OnNodesChanged(object? sender, EventArgs e)
        {
            Load(_project.Snapshot);
        }

        private void OnConnectionChanged(object? sender, EventArgs e)
        {
            RefreshNodeConnectionStates();
            DeleteNodeCommand.NotifyCanExecuteChanged();
        }

        private void RefreshNodeConnectionStates()
        {
            foreach (var node in Nodes)
            {
                node.IsConnected = _connection.IsNodeConnected(node.Name);
            }
        }

        partial void OnSelectedNodeChanged(NodeItemViewModel? value)
        {
            OnPropertyChanged(nameof(HasSelection));
            Connection.Load(value);
            DeleteNodeCommand.NotifyCanExecuteChanged();
        }
    }
}
