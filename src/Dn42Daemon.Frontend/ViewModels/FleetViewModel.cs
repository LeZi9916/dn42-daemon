using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class FleetViewModel : ObservableObject
    {
        private readonly IProjectService _project;

        [ObservableProperty]
        private NodeItemViewModel? _selectedNode;

        [ObservableProperty]
        private string _summary = "尚未加载项目。";

        public FleetViewModel(IProjectService project)
        {
            ArgumentNullException.ThrowIfNull(project);
            _project = project;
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
            Summary = $"{Nodes.Count} 个节点 · {snapshot.GlobalBlocks.Blocks.Count} 个全局块 · {snapshot.Assets.Count} 个资产";
        }

        [RelayCommand]
        private void Refresh()
        {
            Load(_project.Snapshot);
        }

        partial void OnSelectedNodeChanged(NodeItemViewModel? value)
        {
            OnPropertyChanged(nameof(HasSelection));
        }
    }
}
