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
    /// <summary>
    /// View model that manages peers state and user interactions.
    /// </summary>
    public sealed partial class PeersViewModel : ObservableObject, IDisposable
    {
        /// <summary>
        /// Backing field that stores the blocks.
        /// </summary>
        private readonly BirdBlocksViewModel _blocks;
        /// <summary>
        /// Backing field that stores the project.
        /// </summary>
        private readonly IProjectService _project;
        /// <summary>
        /// Backing field that stores the connection.
        /// </summary>
        private readonly IDaemonConnection _connection;
        /// <summary>
        /// Backing field that stores the peer Editor.
        /// </summary>
        private readonly IPeerEditorService _peerEditor;
        /// <summary>
        /// Backing field that stores the scope Filters.
        /// </summary>
        private readonly IReadOnlyList<ScopeFilterOption> _scopeFilters = ScopeFilterOption.Options;
        /// <summary>
        /// Backing field that stores the attached Peer.
        /// </summary>
        private PeerRowViewModel? _attachedPeer;
        /// <summary>
        /// Backing field that stores the disposed.
        /// </summary>
        private bool _disposed;
        /// <summary>
        /// Backing field that stores the syncing Global Override.
        /// </summary>
        private bool _syncingGlobalOverride;

        /// <summary>
        /// Initializes a new instance of the PeersViewModel class.
        /// </summary>
        /// <param name="blocks">The blocks.</param>
        /// <param name="project">The project to use.</param>
        /// <param name="connection">The connection.</param>
        /// <param name="peerEditor">The peer Editor.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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

        /// <summary>
        /// Gets or sets the peers.
        /// </summary>
        public ObservableCollection<PeerRowViewModel> Peers { get; } = [];

        /// <summary>
        /// Gets or sets the visible Peers.
        /// </summary>
        public ObservableCollection<PeerRowViewModel> VisiblePeers { get; } = [];

        /// <summary>
        /// Gets or sets the templates.
        /// </summary>
        public ObservableCollection<string> Templates { get; } = [];

        /// <summary>
        /// Gets or sets the scope Filters.
        /// </summary>
        public IReadOnlyList<ScopeFilterOption> ScopeFilters => _scopeFilters;

        /// <summary>
        /// Gets or sets the editor.
        /// </summary>
        public PeerEditorViewModel Editor { get; }

        /// <summary>Read-only information about the selected peer, shown in the page side panel.</summary>
        public PeerDetailsViewModel Details { get; }

        /// <summary>
        /// Gets a value indicating whether project is available.
        /// </summary>
        public bool HasProject => IsProjectLoaded;

        /// <summary>
        /// Gets a value indicating whether peers is available.
        /// </summary>
        public bool HasPeers => Peers.Count > 0;

        /// <summary>
        /// Gets a value indicating whether visible Peers is available.
        /// </summary>
        public bool HasVisiblePeers => VisiblePeers.Count > 0;

        /// <summary>
        /// Backing field for the selected Peer observable property.
        /// </summary>
        [ObservableProperty]
        private PeerRowViewModel? _selectedPeer;

        /// <summary>
        /// Backing field for the selected Scope Filter observable property.
        /// </summary>
        [ObservableProperty]
        private ScopeFilterOption _selectedScopeFilter = ScopeFilterOption.Default;

        /// <summary>
        /// Backing field for the selected Global Disabled For Node observable property.
        /// </summary>
        [ObservableProperty]
        private bool _selectedGlobalDisabledForNode;

        /// <summary>
        /// Backing field for the can Toggle Selected Global For Node observable property.
        /// </summary>
        [ObservableProperty]
        private bool _canToggleSelectedGlobalForNode;

        /// <summary>
        /// Backing field for the selected Global Override Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _selectedGlobalOverrideText = string.Empty;

        /// <summary>
        /// Backing field for the search Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _searchText = string.Empty;

        /// <summary>
        /// Backing field for the summary observable property.
        /// </summary>
        [ObservableProperty]
        private string _summary = "尚未加载项目。";

        /// <summary>
        /// Backing field for the status Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _statusText = "选择节点后查看 BGP Peer。";

        /// <summary>
        /// Backing field for the error Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _errorText = string.Empty;

        /// <summary>
        /// Backing field for the has Error observable property.
        /// </summary>
        [ObservableProperty]
        private bool _hasError;

        /// <summary>
        /// Backing field for the is Busy observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isBusy;

        /// <summary>
        /// Backing field for the is Connected observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isConnected;

        /// <summary>
        /// Backing field for the is Project Loaded observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isProjectLoaded;

        /// <summary>
        /// Backing field for the up Count observable property.
        /// </summary>
        [ObservableProperty]
        private int _upCount;

        /// <summary>
        /// Backing field for the down Count observable property.
        /// </summary>
        [ObservableProperty]
        private int _downCount;

        /// <summary>
        /// Backing field for the pending Count observable property.
        /// </summary>
        [ObservableProperty]
        private int _pendingCount;

        /// <summary>
        /// Gets or sets the node Name.
        /// </summary>
        public string NodeName => _blocks.SelectedNodeName ?? "未选择节点";

        /// <summary>
        /// Gets a value indicating whether add Peer is allowed.
        /// </summary>
        public bool CanAddPeer => IsProjectLoaded && _blocks.SelectedNodeName is not null;

        /// <summary>
        /// Raised when open Block Requested occurs.
        /// </summary>
        public event Action<BlockRowViewModel>? OpenBlockRequested;

        /// <summary>
        /// Performs activate.
        /// </summary>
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

        /// <summary>
        /// Performs rebuild Peers.
        /// </summary>
        /// <param name="preferredKey">The optional preferred Key.</param>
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

        /// <summary>
        /// Refreshes the the value.
        /// </summary>
        [RelayCommand]
        private void Refresh()
        {
            IsProjectLoaded = _project.IsLoaded;
            RebuildPeers();
        }

        /// <summary>
        /// Refreshes the sessions.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand(CanExecute = nameof(CanRefreshSessions))]
        private async Task RefreshSessions()
        {
            await RefreshSessionsAsync();
        }

        /// <summary>
        /// Adds the peer.
        /// </summary>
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

        /// <summary>
        /// Opens the in Blocks.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanOpenInBlocks))]
        private void OpenInBlocks()
        {
            if (SelectedPeer is not null)
            {
                OpenBlockRequested?.Invoke(SelectedPeer.Block);
            }
        }

        /// <summary>
        /// Performs edit Peer Async.
        /// </summary>
        /// <returns>The task.</returns>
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

        /// <summary>
        /// Determines whether edit Peer.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanEditPeer()
        {
            return SelectedPeer is not null;
        }

        /// <summary>
        /// Refreshes the sessions Async.
        /// </summary>
        /// <returns>The task.</returns>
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

        /// <summary>
        /// Applies the peer States.
        /// </summary>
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

        /// <summary>
        /// Refreshes the global Override State.
        /// </summary>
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

        /// <summary>
        /// Applies the filter.
        /// </summary>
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

        /// <summary>
        /// Updates the summary.
        /// </summary>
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

        /// <summary>
        /// Performs ensure Selection Visible.
        /// </summary>
        private void EnsureSelectionVisible()
        {
            if (SelectedPeer is not null && VisiblePeers.Contains(SelectedPeer))
            {
                return;
            }

            SelectedPeer = VisiblePeers.FirstOrDefault();
        }

        /// <summary>
        /// Builds the context.
        /// </summary>
        /// <param name="selected">The optional selected.</param>
        /// <returns>The resulting bird Peer Validation Context.</returns>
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

        /// <summary>
        /// Creates a peer Name.
        /// </summary>
        /// <returns>The resulting string.</returns>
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

        /// <summary>
        /// Handles the selected Peer Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnSelectedPeerChanged(PeerRowViewModel? value)
        {
            AttachSelectedPeer(value);
            Editor.Load(value, BuildContext(value), Templates);
            OpenInBlocksCommand.NotifyCanExecuteChanged();
            EditPeerCommand.NotifyCanExecuteChanged();
            RefreshGlobalOverrideState();
            RefreshDetails();
        }

        /// <summary>
        /// Performs attach Selected Peer.
        /// </summary>
        /// <param name="peer">The peer to process.</param>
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

        /// <summary>
        /// Handles the selected Peer Property Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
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

        /// <summary>
        /// Handles the selected Scope Filter Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnSelectedScopeFilterChanged(ScopeFilterOption value)
        {
            ApplyFilter();
            EnsureSelectionVisible();
            OnPropertyChanged(nameof(HasVisiblePeers));
        }

        /// <summary>
        /// Handles the selected Global Disabled For Node Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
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

        /// <summary>
        /// Handles the search Text Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnSearchTextChanged(string value)
        {
            ApplyFilter();
            EnsureSelectionVisible();
        }

        /// <summary>
        /// Handles the is Connected Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnIsConnectedChanged(bool value)
        {
            RefreshSessionsCommand.NotifyCanExecuteChanged();
        }

        /// <summary>
        /// Determines whether refresh Sessions.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanRefreshSessions()
        {
            return IsConnected && !IsBusy && Peers.Count > 0;
        }

        /// <summary>
        /// Determines whether add Peer Command.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanAddPeerCommand()
        {
            return CanAddPeer;
        }

        /// <summary>
        /// Determines whether open In Blocks.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanOpenInBlocks()
        {
            return SelectedPeer is not null;
        }

        /// <summary>
        /// Handles the block List Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnBlockListChanged(object? sender, EventArgs e)
        {
            IsProjectLoaded = _project.IsLoaded;
            RebuildPeers();
        }

        /// <summary>
        /// Handles the block State Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnBlockStateChanged(object? sender, EventArgs e)
        {
            RefreshGlobalOverrideState();
            ApplyPeerStates();
            UpdateSummary();
        }

        /// <summary>
        /// Handles the connection Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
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

        /// <summary>
        /// Handles the editor Saved event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnEditorSaved(object? sender, EventArgs e)
        {
            UpdateSummary();
            RefreshDetails();
            StatusText = "Peer 已应用，点击顶部“保存项目”写入磁盘。";
        }

        /// <summary>
        /// Handles the project Saved event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnProjectSaved(object? sender, EventArgs e)
        {
            if (Peers.Count > 0)
            {
                StatusText = "Peer 配置已保存。";
            }
        }

        /// <summary>
        /// Handles the editor Delete Requested event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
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

        /// <summary>
        /// Raises the peer Collection Changed notification.
        /// </summary>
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
