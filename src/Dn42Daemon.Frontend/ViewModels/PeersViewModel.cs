using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class PeersViewModel : ObservableObject, IDisposable
    {
        private readonly BirdBlocksViewModel _blocks;
        private readonly IProjectService _project;
        private readonly IDaemonConnection _connection;
        private readonly IPeerEditorService _peerEditor;
        private readonly IReadOnlyList<ScopeFilterOption> _scopeFilters = ScopeFilterOption.Options;
        private PeerRowViewModel? _attachedPeer;
        private bool _disposed;
        private bool _syncingGlobalOverride;

        public PeersViewModel(
            BirdBlocksViewModel blocks,
            IProjectService project,
            IDaemonConnection connection,
            IPeerEditorService peerEditor)
        {
            ArgumentNullException.ThrowIfNull(blocks);
            ArgumentNullException.ThrowIfNull(project);
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(peerEditor);

            _blocks = blocks;
            _project = project;
            _connection = connection;
            _peerEditor = peerEditor;
            Editor = new PeerEditorViewModel();
            Details = new PeerDetailsViewModel();
            Editor.Saved += OnEditorSaved;
            Editor.DeleteRequested += OnEditorDeleteRequested;
            _blocks.BlockListChanged += OnBlockListChanged;
            _blocks.BlockStateChanged += OnBlockStateChanged;
            _blocks.ProjectSaved += OnProjectSaved;
            _connection.ConnectionChanged += OnConnectionChanged;
            IsConnected = connection.IsConnected;
            IsProjectLoaded = project.IsLoaded;
        }

        public ObservableCollection<PeerRowViewModel> Peers { get; } = [];

        public ObservableCollection<PeerRowViewModel> VisiblePeers { get; } = [];

        public ObservableCollection<string> Templates { get; } = [];

        public IReadOnlyList<ScopeFilterOption> ScopeFilters => _scopeFilters;

        public PeerEditorViewModel Editor { get; }

        /// <summary>Read-only information about the selected peer, shown in the page side panel.</summary>
        public PeerDetailsViewModel Details { get; }

        public bool HasProject => IsProjectLoaded;

        public bool HasPeers => Peers.Count > 0;

        public bool HasVisiblePeers => VisiblePeers.Count > 0;

        [ObservableProperty]
        private PeerRowViewModel? _selectedPeer;

        [ObservableProperty]
        private ScopeFilterOption _selectedScopeFilter = ScopeFilterOption.Default;

        [ObservableProperty]
        private bool _selectedGlobalDisabledForNode;

        [ObservableProperty]
        private bool _canToggleSelectedGlobalForNode;

        [ObservableProperty]
        private string _selectedGlobalOverrideText = string.Empty;

        [ObservableProperty]
        private string _searchText = string.Empty;

        [ObservableProperty]
        private string _summary = "尚未加载项目。";

        [ObservableProperty]
        private string _statusText = "选择节点后查看 BGP Peer。";

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private bool _hasError;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private bool _isProjectLoaded;

        [ObservableProperty]
        private int _upCount;

        [ObservableProperty]
        private int _downCount;

        [ObservableProperty]
        private int _pendingCount;

        public string NodeName => _blocks.SelectedNodeName ?? "未选择节点";

        public bool CanAddPeer => IsProjectLoaded && _blocks.SelectedNodeName is not null;

        public event Action<BlockRowViewModel>? OpenBlockRequested;

        public void Activate()
        {
            RebuildPeers();
            if (IsConnected)
            {
                _ = RefreshSessionsAsync();
            }
            else
            {
                foreach (var peer in Peers)
                {
                    peer.SetNoConnection();
                }

                StatusText = "未连接 daemon，仅显示本地 Peer 配置。";
            }
        }

        public void RebuildPeers(string? preferredKey = null)
        {
            var previousKey = preferredKey ?? SelectedPeer?.Key;
            SelectedPeer = null;
            Peers.Clear();
            VisiblePeers.Clear();
            Templates.Clear();
            UpCount = 0;
            DownCount = 0;
            PendingCount = 0;
            Editor.Load(null, BuildContext(null), Templates);

            if (!_project.IsLoaded || _blocks.Blocks.Count == 0)
            {
                IsProjectLoaded = _project.IsLoaded;
                UpCount = 0;
                DownCount = 0;
                PendingCount = 0;
                RefreshDetails();
                Summary = IsProjectLoaded ? $"{NodeName} · 尚未加载配置块" : "尚未加载项目。";
                StatusText = IsProjectLoaded ? "请选择一个节点。" : "打开项目后可管理 Peer。";
                NotifyPeerCollectionChanged();
                return;
            }

            var templateNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var block in _blocks.Blocks)
            {
                if (BirdPeerConfigParser.TryGetTemplateName(block.Content, out var templateName) &&
                    templateNames.Add(templateName))
                {
                    Templates.Add(templateName);
                }

                if (!BirdPeerConfigParser.LooksLikeBgppPeer(block.Content))
                {
                    continue;
                }

                Peers.Add(new PeerRowViewModel(block));
            }

            IsProjectLoaded = true;
            ApplyFilter();
            UpdateSummary();
            ApplyPeerStates();
            SelectedPeer = VisiblePeers.FirstOrDefault(peer =>
                    string.Equals(peer.Key, previousKey, StringComparison.Ordinal))
                ?? VisiblePeers.FirstOrDefault();
            RefreshDetails();
            StatusText = Peers.Count == 0
                ? "当前节点没有 BGP Peer；点击“新增 Peer”开始配置。"
                : $"已加载 {Peers.Count} 个 Peer。";
            NotifyPeerCollectionChanged();
        }

        [RelayCommand]
        private void Refresh()
        {
            IsProjectLoaded = _project.IsLoaded;
            RebuildPeers();
        }

        [RelayCommand(CanExecute = nameof(CanRefreshSessions))]
        private async Task RefreshSessions()
        {
            await RefreshSessionsAsync();
        }

        [RelayCommand(CanExecute = nameof(CanAddPeerCommand))]
        private void AddPeer()
        {
            if (!_project.IsLoaded || _blocks.SelectedNodeName is null)
            {
                StatusText = "尚未加载项目或未选择节点。";
                return;
            }

            var nodeName = _blocks.SelectedNodeName;
            var identity = _project.Snapshot?.Nodes.TryGetValue(nodeName, out var configuration) == true
                ? configuration.Identity
                : new NodeIdentity();
            var name = CreatePeerName();
            var localAsn = identity.InternalAsn > 0
                ? identity.InternalAsn.ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "4242420000";
            var definition = new BirdPeerDefinition
            {
                Name = name,
                RemoteAddress = "192.0.2.1",
                RemoteAs = "4242420000",
                LocalAs = localAsn,
                Ipv4 = new BirdPeerChannel
                {
                    Enabled = true,
                    Import = "none",
                    Export = "none"
                }
            };
            var content = BirdPeerConfigWriter.Write(definition);
            var block = _blocks.AddBlock(BirdBlockKind.Peer, $"{nodeName} {name}", content);
            if (block is null)
            {
                StatusText = "新增 Peer 失败：无法创建配置块。";
                return;
            }

            if (SelectedScopeFilter.Value == BlockScopeFilter.Global)
            {
                SelectedScopeFilter = ScopeFilterOption.Default;
            }

            RebuildPeers(block.Key);
            StatusText = "已创建 Peer 占位配置，请修改远端地址和 ASN 后点击“应用 Peer”。";
        }

        [RelayCommand(CanExecute = nameof(CanOpenInBlocks))]
        private void OpenInBlocks()
        {
            if (SelectedPeer is not null)
            {
                OpenBlockRequested?.Invoke(SelectedPeer.Block);
            }
        }

        [RelayCommand(CanExecute = nameof(CanEditPeer))]
        private async Task EditPeerAsync()
        {
            if (SelectedPeer is null)
            {
                return;
            }

            await _peerEditor.ShowAsync(Editor);
            RefreshDetails();
        }

        private bool CanEditPeer()
        {
            return SelectedPeer is not null;
        }

        private async Task RefreshSessionsAsync()
        {
            if (!_connection.IsConnected)
            {
                foreach (var peer in Peers)
                {
                    peer.SetNoConnection();
                }

                StatusText = "未连接 daemon，无法刷新会话状态。";
                return;
            }

            IsBusy = true;
            HasError = false;
            ErrorText = string.Empty;
            RefreshSessionsCommand.NotifyCanExecuteChanged();
            try
            {
                var protocols = await _connection.GetBirdProtocolsAsync(
                    includeAll: true,
                    protocolName: null,
                    CancellationToken.None);
                var byName = protocols
                    .Where(static protocol => string.IsNullOrWhiteSpace(protocol.Proto) ||
                        string.Equals(protocol.Proto, "BGP", StringComparison.OrdinalIgnoreCase))
                    .GroupBy(static protocol => protocol.Name, StringComparer.Ordinal)
                    .ToDictionary(static group => group.Key, static group => group.First(), StringComparer.Ordinal);

                foreach (var peer in Peers)
                {
                    if (!peer.Block.Enabled)
                    {
                        peer.SetDisabled();
                    }
                    else if (byName.TryGetValue(peer.Name, out var protocol))
                    {
                        peer.UpdateSession(protocol);
                    }
                    else
                    {
                        peer.UpdateSession(null);
                    }
                }

                ApplyPeerStates();
                UpdateSummary();
                StatusText = $"已刷新 {Peers.Count} 个 Peer 的会话状态（{DateTime.Now:HH:mm:ss}）。";
            }
            catch (Exception ex)
            {
                HasError = true;
                ErrorText = ConnectionErrors.Describe(ex);
                StatusText = "刷新会话状态失败，已保留上次结果。";
            }
            finally
            {
                IsBusy = false;
                RefreshSessionsCommand.NotifyCanExecuteChanged();
            }
        }

        private void ApplyPeerStates()
        {
            foreach (var peer in Peers)
            {
                if (peer.Block.IsGloballyDisabled)
                {
                    peer.SetDisabled("全局停用");
                }
                else if (peer.Block.IsReplacedForSelectedNode)
                {
                    peer.SetDisabled("被节点块替换");
                }
                else if (peer.Block.IsDisabledForSelectedNode)
                {
                    peer.SetDisabled("本节点停用");
                }
                else if (!peer.Block.Enabled)
                {
                    peer.SetDisabled("已停用");
                }
                else if (!_connection.IsConnected)
                {
                    peer.SetNoConnection();
                }
                else if (peer.IsEstablished || peer.IsPending || peer.IsDown)
                {
                    continue;
                }
            }

            UpCount = Peers.Count(static peer => peer.IsEstablished);
            DownCount = Peers.Count(static peer => peer.IsDown);
            PendingCount = Peers.Count(static peer => peer.IsPending);
        }

        private void RefreshGlobalOverrideState()
        {
            var peer = SelectedPeer;
            var isGlobal = peer?.IsGlobal == true;
            BirdBlockSet? nodeSet = null;
            if (_blocks.SelectedNodeName is { } nodeName)
            {
                _project.Snapshot?.NodeBlocks.TryGetValue(nodeName, out nodeSet);
            }

            var globallyDisabled = isGlobal && !peer!.Block.Enabled;
            var replacedForNode = isGlobal && peer!.Block.IsReplacedForSelectedNode;
            var canOverride = isGlobal && nodeSet is not null && !globallyDisabled && !replacedForNode;
            var disabledForNode = canOverride &&
                nodeSet!.DisabledGlobalBlockIds.Contains(peer!.Block.Id);

            _syncingGlobalOverride = true;
            try
            {
                CanToggleSelectedGlobalForNode = canOverride;
                SelectedGlobalDisabledForNode = disabledForNode;
                SelectedGlobalOverrideText = !isGlobal
                    ? string.Empty
                    : globallyDisabled
                        ? "全局已停用；节点级覆盖不会生效。"
                        : replacedForNode
                            ? "当前节点已有替换块；节点级停用不适用。"
                            : nodeSet is null
                                ? "请选择节点以设置节点级覆盖。"
                                : disabledForNode
                                    ? "当前节点已停用此全局 Peer。"
                                    : "当前节点使用此全局 Peer。";
            }
            finally
            {
                _syncingGlobalOverride = false;
            }
        }

        private void ApplyFilter()
        {
            VisiblePeers.Clear();
            var query = SearchText.Trim();
            foreach (var peer in Peers)
            {
                if (!SelectedScopeFilter.Matches(peer.IsGlobal))
                {
                    continue;
                }

                if (query.Length == 0 ||
                    peer.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    peer.RemoteAddress.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    peer.RemoteAs.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    peer.Template.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    VisiblePeers.Add(peer);
                }
            }

            OnPropertyChanged(nameof(HasVisiblePeers));
        }

        private void UpdateSummary()
        {
            if (!IsProjectLoaded)
            {
                Summary = "尚未加载项目。";
                return;
            }

            Summary = Peers.Count == 0
                ? $"{NodeName} · 0 个 Peer"
                : $"{NodeName} · {Peers.Count} 个 Peer · {UpCount} 个 Established · {PendingCount} 个连接中 · {DownCount} 个断开";
        }

        private void EnsureSelectionVisible()
        {
            if (SelectedPeer is not null && VisiblePeers.Contains(SelectedPeer))
            {
                return;
            }

            SelectedPeer = VisiblePeers.FirstOrDefault();
        }

        private BirdPeerValidationContext BuildContext(PeerRowViewModel? selected)
        {
            var nodeName = _blocks.SelectedNodeName;
            NodeConfiguration? configuration = null;
            NodeIdentity identity = new();
            if (nodeName is not null &&
                _project.Snapshot?.Nodes.TryGetValue(nodeName, out var nodeConfiguration) == true)
            {
                configuration = nodeConfiguration;
                identity = nodeConfiguration.Identity;
            }

            var variables = configuration is null
                ? BirdVariableRenderer.BuildValues(new NodeConfiguration { Name = nodeName ?? string.Empty })
                : BirdVariableRenderer.BuildValues(configuration);

            var names = new HashSet<string>(StringComparer.Ordinal);
            var addresses = new HashSet<string>(StringComparer.Ordinal);
            foreach (var peer in Peers)
            {
                if (ReferenceEquals(peer, selected) || string.IsNullOrWhiteSpace(peer.Name))
                {
                    continue;
                }

                names.Add(peer.Name);
                var rendered = BirdVariableRenderer.Render(peer.RemoteAddress, variables);
                if (rendered.Success &&
                    BirdPeerConfigValidator.TryParseAddress(rendered.Text, out var address))
                {
                    addresses.Add(address!.ToString());
                }
            }

            return new BirdPeerValidationContext
            {
                TemplateNames = new HashSet<string>(Templates, StringComparer.Ordinal),
                ExistingNames = names,
                ExistingRemoteAddresses = addresses,
                DefaultLocalAsn = identity.InternalAsn > 0 ? identity.InternalAsn : null,
                DefaultSourceAddress4 = identity.OwnIpv4,
                DefaultSourceAddress6 = identity.OwnIpv6,
                Variables = variables
            };
        }

        private string CreatePeerName()
        {
            var existing = new HashSet<string>(Peers.Select(static peer => peer.Name), StringComparer.Ordinal);
            var index = 1;
            while (existing.Contains("peer_" + index.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            {
                index++;
            }

            return "peer_" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        partial void OnSelectedPeerChanged(PeerRowViewModel? value)
        {
            AttachSelectedPeer(value);
            Editor.Load(value, BuildContext(value), Templates);
            OpenInBlocksCommand.NotifyCanExecuteChanged();
            EditPeerCommand.NotifyCanExecuteChanged();
            RefreshGlobalOverrideState();
            RefreshDetails();
        }

        private void AttachSelectedPeer(PeerRowViewModel? peer)
        {
            if (_attachedPeer is not null)
            {
                _attachedPeer.PropertyChanged -= OnSelectedPeerPropertyChanged;
            }

            _attachedPeer = peer;
            if (_attachedPeer is not null)
            {
                _attachedPeer.PropertyChanged += OnSelectedPeerPropertyChanged;
            }
        }

        private void OnSelectedPeerPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            // Session state, block content, enabled state and parse results all feed the details
            // panel, so any change of the selected row rebuilds it (including the preview).
            RefreshDetails();
        }

        /// <summary>
        /// Rebuilds the side panel for the selected peer using the selected node's variables. This
        /// replaces the previous whole-node bird.conf preview, which showed an unrelated config.
        /// </summary>
        private void RefreshDetails()
        {
            NodeConfiguration? node = null;
            var nodeName = _blocks.SelectedNodeName;
            if (nodeName is not null && _project.Snapshot is not null)
            {
                _project.Snapshot.Nodes.TryGetValue(nodeName, out node);
            }

            Details.Load(
                SelectedPeer,
                node,
                node is null ? null : BirdVariableRenderer.BuildValues(node));
        }

        partial void OnSelectedScopeFilterChanged(ScopeFilterOption value)
        {
            ApplyFilter();
            EnsureSelectionVisible();
            OnPropertyChanged(nameof(HasVisiblePeers));
        }

        partial void OnSelectedGlobalDisabledForNodeChanged(bool value)
        {
            if (_syncingGlobalOverride || SelectedPeer is null)
            {
                return;
            }

            if (_blocks.SetGlobalBlockDisabledForNode(SelectedPeer.Block, value))
            {
                StatusText = value
                    ? $"已在节点 {NodeName} 停用全局 Peer '{SelectedPeer.Name}'。"
                    : $"已在节点 {NodeName} 恢复全局 Peer '{SelectedPeer.Name}'。";
            }

            RefreshGlobalOverrideState();
        }

        partial void OnSearchTextChanged(string value)
        {
            ApplyFilter();
            EnsureSelectionVisible();
        }

        partial void OnIsConnectedChanged(bool value)
        {
            RefreshSessionsCommand.NotifyCanExecuteChanged();
        }

        private bool CanRefreshSessions()
        {
            return IsConnected && !IsBusy && Peers.Count > 0;
        }

        private bool CanAddPeerCommand()
        {
            return CanAddPeer;
        }

        private bool CanOpenInBlocks()
        {
            return SelectedPeer is not null;
        }

        private void OnBlockListChanged(object? sender, EventArgs e)
        {
            IsProjectLoaded = _project.IsLoaded;
            RebuildPeers();
        }

        private void OnBlockStateChanged(object? sender, EventArgs e)
        {
            RefreshGlobalOverrideState();
            ApplyPeerStates();
            UpdateSummary();
        }

        private void OnConnectionChanged(object? sender, EventArgs e)
        {
            IsConnected = _connection.IsConnected;
            if (!IsConnected)
            {
                foreach (var peer in Peers)
                {
                    peer.SetNoConnection();
                }

                UpCount = 0;
                DownCount = 0;
                PendingCount = 0;
                UpdateSummary();
                StatusText = "连接已断开，Peer 列表保留本地配置。";
            }

            RefreshSessionsCommand.NotifyCanExecuteChanged();
        }

        private void OnEditorSaved(object? sender, EventArgs e)
        {
            UpdateSummary();
            RefreshDetails();
            StatusText = "Peer 已应用，点击顶部“保存项目”写入磁盘。";
        }

        private void OnProjectSaved(object? sender, EventArgs e)
        {
            if (Peers.Count > 0)
            {
                StatusText = "Peer 配置已保存。";
            }
        }

        private void OnEditorDeleteRequested(object? sender, EventArgs e)
        {
            if (SelectedPeer is null)
            {
                return;
            }

            var name = SelectedPeer.Name;
            if (_blocks.DeleteBlock(SelectedPeer.Block))
            {
                RebuildPeers();
                StatusText = $"已删除 Peer '{name}'。";
            }
            else
            {
                StatusText = $"删除 Peer '{name}' 失败。";
            }
        }

        private void NotifyPeerCollectionChanged()
        {
            OnPropertyChanged(nameof(HasProject));
            OnPropertyChanged(nameof(HasPeers));
            OnPropertyChanged(nameof(HasVisiblePeers));
            OnPropertyChanged(nameof(NodeName));
            AddPeerCommand.NotifyCanExecuteChanged();
            OpenInBlocksCommand.NotifyCanExecuteChanged();
            EditPeerCommand.NotifyCanExecuteChanged();
            RefreshSessionsCommand.NotifyCanExecuteChanged();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            AttachSelectedPeer(null);
            Editor.Saved -= OnEditorSaved;
            Editor.DeleteRequested -= OnEditorDeleteRequested;
            _blocks.BlockListChanged -= OnBlockListChanged;
            _blocks.BlockStateChanged -= OnBlockStateChanged;
            _blocks.ProjectSaved -= OnProjectSaved;
            _connection.ConnectionChanged -= OnConnectionChanged;
        }
    }
}
