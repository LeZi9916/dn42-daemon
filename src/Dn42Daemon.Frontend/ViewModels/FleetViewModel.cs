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
            INodeEditorService nodeEditor)
        {
            ArgumentNullException.ThrowIfNull(project);
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(profiles);
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(nodeEditor);

            _project = project;
            _settings = settings;
            _nodeEditor = nodeEditor;
            Connection = new FleetConnectionViewModel(project, connection, profiles, settings);
            _project.NodesChanged += OnNodesChanged;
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
                    snapshot.GlobalBlocks.Blocks.Count));
            }

            SelectedNode = Nodes.FirstOrDefault(node => string.Equals(node.Name, previousName, StringComparison.Ordinal)) ?? Nodes.FirstOrDefault();
            Connection.Load(SelectedNode);
            Summary = $"{Nodes.Count} 个节点 · {snapshot.GlobalBlocks.Blocks.Count} 个全局块 · {snapshot.Assets.Count} 个资产";
            AddNodeCommand.NotifyCanExecuteChanged();
            EditNodeCommand.NotifyCanExecuteChanged();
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
            editor.Load(existing, existing.Identity, existing.Connection, _settings, _project.Snapshot);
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

        private bool CanEditNode()
        {
            return _project.IsLoaded;
        }

        private void OnNodesChanged(object? sender, EventArgs e)
        {
            Load(_project.Snapshot);
        }

        partial void OnSelectedNodeChanged(NodeItemViewModel? value)
        {
            OnPropertyChanged(nameof(HasSelection));
            Connection.Load(value);
        }
    }
}
