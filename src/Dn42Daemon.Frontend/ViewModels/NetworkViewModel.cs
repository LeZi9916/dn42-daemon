using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Network resources page: desired interfaces/tunnels/secrets from the project (editable offline)
    /// plus the node's live state, drift and a manual reconcile trigger.
    /// </summary>
    public sealed partial class NetworkViewModel : ObservableObject, IDisposable
    {
        private readonly IProjectService _project;
        private readonly IConnectionService _connection;
        private readonly ISecretVault _secretVault;
        private readonly IResourceEditorService _editor;
        private readonly IDialogService _dialogs;
        private StateSnapshot? _remoteState;
        private bool _isLoading;
        private bool _disposed;

        [ObservableProperty]
        private string? _selectedNodeName;

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private string _connectionSummary = "未连接 daemon";

        [ObservableProperty]
        private string _desiredSummary = "尚未加载项目。";

        [ObservableProperty]
        private string _secretSummary = "未引用密钥。";

        [ObservableProperty]
        private string _liveSummary = "尚未拉取节点实况。";

        [ObservableProperty]
        private string _driftSummary = "尚未拉取漂移信息。";

        [ObservableProperty]
        private string _reconcileSummary = "对账由 daemon 后台按 network.reconcileSeconds 周期执行。";

        [ObservableProperty]
        private string _statusText = "选择节点后可编辑接口、隧道与密钥。";

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private bool _hasError;

        [ObservableProperty]
        private bool _isLiveLoaded;

        [ObservableProperty]
        private bool _hasDrift;

        [ObservableProperty]
        private string _lastReconciledText = ViewModelFormat.Dash;

        [ObservableProperty]
        private SecretRowViewModel? _selectedSecret;

        [ObservableProperty]
        private string _secretValueDraft = string.Empty;

        [ObservableProperty]
        private string _secretDraftHint = "密钥值只写入本机密钥库（%APPDATA%/Dn42Daemon/secrets），不会保存到项目文件。";

        public NetworkViewModel(
            IProjectService project,
            IConnectionService connection,
            ISecretVault secretVault,
            IResourceEditorService editor,
            IDialogService dialogs)
        {
            ArgumentNullException.ThrowIfNull(project);
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(secretVault);
            ArgumentNullException.ThrowIfNull(editor);
            ArgumentNullException.ThrowIfNull(dialogs);

            _project = project;
            _connection = connection;
            _secretVault = secretVault;
            _editor = editor;
            _dialogs = dialogs;

            _connection.ConnectionChanged += OnConnectionChanged;
            _project.NodesChanged += OnNodesChanged;
            UpdateConnectionState();
        }

        public ObservableCollection<InterfaceRowViewModel> Interfaces { get; } = [];

        public ObservableCollection<TunnelRowViewModel> Tunnels { get; } = [];

        public ObservableCollection<SecretRowViewModel> Secrets { get; } = [];

        public ObservableCollection<LiveInterfaceRowViewModel> LiveInterfaces { get; } = [];

        public ObservableCollection<LiveTunnelRowViewModel> LiveTunnels { get; } = [];

        public ObservableCollection<DriftRowViewModel> Drift { get; } = [];

        public bool HasNode => !string.IsNullOrWhiteSpace(SelectedNodeName);

        public bool CanEditResources => _project.IsLoaded && HasNode;

        public string ReconcileButtonLabel => _connection.IsSupported(DaemonEndpoints.Reconcile)
            ? "立即对账"
            : "对账需要升级 daemon";

        /// <summary>Loads the desired side from the project snapshot.</summary>
        public void Load(ProjectSnapshot? snapshot)
        {
            _isLoading = true;
            try
            {
                var previous = SelectedNodeName;
                var nodes = snapshot?.Project.Nodes ?? [];
                if (previous is null || !nodes.Contains(previous, StringComparer.Ordinal))
                {
                    SelectedNodeName = nodes.FirstOrDefault();
                }

                RebuildDesired();
            }
            finally
            {
                _isLoading = false;
            }

            OnPropertyChanged(nameof(HasNode));
            OnPropertyChanged(nameof(CanEditResources));
            OnPropertyChanged(nameof(ReconcileButtonLabel));
            RefreshCommands();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _connection.ConnectionChanged -= OnConnectionChanged;
            _project.NodesChanged -= OnNodesChanged;
        }

        [RelayCommand(CanExecute = nameof(CanRefresh))]
        private async Task RefreshAsync()
        {
            if (!HasNode)
            {
                return;
            }

            IsBusy = true;
            ClearError();
            StatusText = "正在拉取 " + SelectedNodeName + " 的网络实况 ...";
            try
            {
                _remoteState = await _connection.GetStateAsync(CancellationToken.None);
                UpdateRemoteState(_remoteState);
                var live = await _connection.GetNetworkStateAsync(CancellationToken.None);
                ApplyLiveState(live);
                ClearError();
                StatusText = IsLiveLoaded
                    ? $"已刷新实况（{DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}）。"
                    : StatusText;
            }
            catch (Exception exception)
            {
                SetError("刷新网络实况失败：" + ConnectionErrors.Describe(exception));
                StatusText = "刷新失败，已保留上次数据。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanReconcile))]
        private async Task ReconcileAsync()
        {
            IsBusy = true;
            ClearError();
            StatusText = "正在触发对账 ...";
            try
            {
                var response = await _connection.ReconcileAsync(CancellationToken.None);
                ReconcileSummary = response.Changed
                    ? "对账已修复受管漂移：" + ViewModelFormat.Time(response.ReconciledAt)
                    : "对账完成：没有发现需要修复的漂移（" + ViewModelFormat.Time(response.ReconciledAt) + "）。";
                if (response.State is not null)
                {
                    _remoteState = response.State;
                    UpdateRemoteState(response.State);
                }

                var live = await _connection.GetNetworkStateAsync(CancellationToken.None);
                ApplyLiveState(live);
                StatusText = "对账完成。";
            }
            catch (Exception exception)
            {
                SetError("触发对账失败：" + ConnectionErrors.Describe(exception));
                StatusText = "对账失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanEditResourcesCommand))]
        private async Task AddInterfaceAsync()
        {
            var node = RequireNodeConfiguration();
            if (node is null)
            {
                return;
            }

            var editor = new InterfaceEditorViewModel();
            editor.Load(
                existing: null,
                id => node.Interfaces.Any(item => string.Equals(item.Id, id, StringComparison.Ordinal)),
                suggestedId: NextId("iface", node.Interfaces.Select(static item => item.Id)),
                suggestedName: NextId("dn42d", node.Interfaces.Select(static item => item.Name)));
            var result = await _editor.ShowInterfaceAsync(editor);
            if (result is null)
            {
                return;
            }

            ApplyResources(node, [.. node.Interfaces, result], [.. node.Tunnels]);
        }

        [RelayCommand(CanExecute = nameof(CanEditResourcesCommand))]
        private async Task EditInterfaceAsync(InterfaceRowViewModel? row)
        {
            var node = RequireNodeConfiguration();
            if (row is null || node is null)
            {
                return;
            }

            var editor = new InterfaceEditorViewModel();
            editor.Load(
                row.Desired,
                id => node.Interfaces.Any(item => !string.Equals(item.Id, row.Desired.Id, StringComparison.Ordinal) &&
                                                  string.Equals(item.Id, id, StringComparison.Ordinal)));
            var result = await _editor.ShowInterfaceAsync(editor);
            if (result is null)
            {
                return;
            }

            var interfaces = node.Interfaces
                .Select(item => string.Equals(item.Id, row.Desired.Id, StringComparison.Ordinal) ? result : item)
                .ToList();
            ApplyResources(node, interfaces, [.. node.Tunnels]);
        }

        [RelayCommand(CanExecute = nameof(CanDeleteResourcesCommand))]
        private async Task DeleteInterfaceAsync(InterfaceRowViewModel? row)
        {
            var node = RequireNodeConfiguration();
            if (row is null || node is null)
            {
                return;
            }

            var confirmed = await _dialogs.ConfirmAsync(
                "移除接口",
                $"确定从节点“{node.Name}”的期望状态中移除接口“{row.Name}”吗？\n\n" +
                "保存并推送后 daemon 会删除该接口（物理网卡只会撤销受管地址与 up 状态）。",
                "移除",
                "取消");
            if (!confirmed)
            {
                return;
            }

            ApplyResources(
                node,
                [.. node.Interfaces.Where(item => !string.Equals(item.Id, row.Desired.Id, StringComparison.Ordinal))],
                [.. node.Tunnels]);
        }

        [RelayCommand(CanExecute = nameof(CanEditResourcesCommand))]
        private async Task AddTunnelAsync()
        {
            var node = RequireNodeConfiguration();
            if (node is null)
            {
                return;
            }

            var editor = new TunnelEditorViewModel();
            editor.Load(
                existing: null,
                id => node.Tunnels.Any(item => string.Equals(item.Id, id, StringComparison.Ordinal)),
                _secretVault,
                node.Name,
                suggestedId: NextId("tunnel", node.Tunnels.Select(static item => item.Id)),
                suggestedName: NextId("wg", node.Tunnels.Select(static item => item.Name)));
            var result = await _editor.ShowTunnelAsync(editor);
            if (result is null)
            {
                return;
            }

            ApplyResources(node, [.. node.Interfaces], [.. node.Tunnels, result]);
        }

        [RelayCommand(CanExecute = nameof(CanEditResourcesCommand))]
        private async Task EditTunnelAsync(TunnelRowViewModel? row)
        {
            var node = RequireNodeConfiguration();
            if (row is null || node is null)
            {
                return;
            }

            var editor = new TunnelEditorViewModel();
            editor.Load(
                row.Desired,
                id => node.Tunnels.Any(item => !string.Equals(item.Id, row.Desired.Id, StringComparison.Ordinal) &&
                                               string.Equals(item.Id, id, StringComparison.Ordinal)),
                _secretVault,
                node.Name);
            var result = await _editor.ShowTunnelAsync(editor);
            if (result is null)
            {
                return;
            }

            var tunnels = node.Tunnels
                .Select(item => string.Equals(item.Id, row.Desired.Id, StringComparison.Ordinal) ? result : item)
                .ToList();
            ApplyResources(node, [.. node.Interfaces], tunnels);
        }

        [RelayCommand(CanExecute = nameof(CanDeleteResourcesCommand))]
        private async Task DeleteTunnelAsync(TunnelRowViewModel? row)
        {
            var node = RequireNodeConfiguration();
            if (row is null || node is null)
            {
                return;
            }

            var confirmed = await _dialogs.ConfirmAsync(
                "移除隧道",
                $"确定从节点“{node.Name}”的期望状态中移除隧道“{row.Name}”吗？\n\n" +
                "保存并推送后 daemon 会删除该隧道；本地密钥值仍保留在密钥库中，可在推送后手动清理。",
                "移除",
                "取消");
            if (!confirmed)
            {
                return;
            }

            ApplyResources(
                node,
                [.. node.Interfaces],
                [.. node.Tunnels.Where(item => !string.Equals(item.Id, row.Desired.Id, StringComparison.Ordinal))]);
        }

        [RelayCommand(CanExecute = nameof(CanSaveSecret))]
        private void SaveSecret()
        {
            var node = RequireNodeConfiguration();
            var secretId = SelectedSecret?.SecretId;
            if (node is null || string.IsNullOrWhiteSpace(secretId))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(SecretValueDraft))
            {
                SetError("密钥值不能为空。");
                return;
            }

            try
            {
                _secretVault.SetValue(node.Name, secretId, SecretValueDraft);
                SecretValueDraft = string.Empty;
                ClearError();
                StatusText = $"已保存密钥“{secretId}”到本地密钥库。";
                RebuildSecrets(node);
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
            {
                SetError("保存密钥失败：" + exception.Message);
            }

            RefreshCommands();
        }

        [RelayCommand(CanExecute = nameof(CanClearSecret))]
        private async Task ClearSecretAsync()
        {
            var node = RequireNodeConfiguration();
            var secretId = SelectedSecret?.SecretId;
            if (node is null || string.IsNullOrWhiteSpace(secretId))
            {
                return;
            }

            var confirmed = await _dialogs.ConfirmAsync(
                "清除本地密钥值",
                $"确定清除本地密钥库中的“{secretId}”吗？\n\n" +
                "清除后若节点上也没有该密钥，推送会失败；节点上已有的值不受影响。",
                "清除",
                "取消");
            if (!confirmed)
            {
                return;
            }

            _secretVault.Remove(node.Name, secretId);
            StatusText = $"已清除本地密钥“{secretId}”。";
            RebuildSecrets(node);
            RefreshCommands();
        }

        partial void OnSelectedNodeNameChanged(string? value)
        {
            OnPropertyChanged(nameof(HasNode));
            OnPropertyChanged(nameof(CanEditResources));
            if (_isLoading)
            {
                return;
            }

            RebuildDesired();
            ResetLiveState();
            RefreshCommands();
        }

        partial void OnSelectedSecretChanged(SecretRowViewModel? value)
        {
            RefreshCommands();
        }

        partial void OnSecretValueDraftChanged(string value)
        {
            RefreshCommands();
        }

        partial void OnIsBusyChanged(bool value)
        {
            RefreshCommands();
        }

        private void RebuildDesired()
        {
            Interfaces.Clear();
            Tunnels.Clear();
            var node = GetSelectedNodeConfiguration();
            if (node is null)
            {
                DesiredSummary = _project.IsLoaded ? "请选择要管理的节点。" : "尚未加载项目。";
                Secrets.Clear();
                SecretSummary = "未引用密钥。";
                return;
            }

            foreach (var item in node.Interfaces.OrderBy(static item => item.Name, StringComparer.Ordinal))
            {
                Interfaces.Add(new InterfaceRowViewModel(
                    item,
                    row => EditInterfaceAsync(row),
                    row => DeleteInterfaceAsync(row)));
            }

            foreach (var item in node.Tunnels.OrderBy(static item => item.Name, StringComparer.Ordinal))
            {
                Tunnels.Add(new TunnelRowViewModel(
                    item,
                    row => EditTunnelAsync(row),
                    row => DeleteTunnelAsync(row)));
            }

            DesiredSummary =
                $"接口 {node.Interfaces.Count} · 隧道 {node.Tunnels.Count} · 自动启动接口 {node.Interfaces.Count(static item => item.AutoStart && item.DesiredState != DesiredPresence.Absent)}";
            RebuildSecrets(node);
        }

        private void RebuildSecrets(NodeConfiguration node)
        {
            Secrets.Clear();
            var referenced = NetworkResourceValidator.CollectSecretReferences(node);
            var remoteById = new Dictionary<string, SecretDescriptor>(StringComparer.Ordinal);
            foreach (var descriptor in _remoteState?.Resources?.Secrets ?? [])
            {
                remoteById[descriptor.Id] = descriptor;
            }

            foreach (var id in referenced)
            {
                var hasLocal = _secretVault.TryGet(node.Name, id, out var value);
                var localFingerprint = hasLocal ? SecretVault.ComputeFingerprint(value) : null;
                Secrets.Add(new SecretRowViewModel(id, localFingerprint, remoteById.GetValueOrDefault(id)));
            }

            SelectedSecret = Secrets.FirstOrDefault();
            var missing = Secrets.Count(static row => row.HasIssue);
            SecretSummary = referenced.Count == 0
                ? "未引用密钥。"
                : missing == 0
                    ? $"引用 {referenced.Count} 个密钥，前置检查通过。"
                    : $"引用 {referenced.Count} 个密钥，其中 {missing} 个缺少值（推送会被拒绝）。";
            OnPropertyChanged(nameof(CanEditResources));
        }

        private void ApplyResources(
            NodeConfiguration node,
            IReadOnlyList<InterfaceDesired> interfaces,
            IReadOnlyList<TunnelDesired> tunnels)
        {
            try
            {
                _project.UpdateNodeResources(node.Name, interfaces, tunnels);
                ClearError();
                StatusText = $"已更新 {node.Name} 的期望资源（保存项目后写入磁盘）。";
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                SetError("更新网络资源失败：" + exception.Message);
                StatusText = "更新失败。";
            }

            RebuildDesired();
            RefreshCommands();
        }

        private void UpdateRemoteState(StateSnapshot state)
        {
            Drift.Clear();
            foreach (var item in state.Drift)
            {
                Drift.Add(new DriftRowViewModel(item));
            }

            HasDrift = Drift.Count > 0;
            DriftSummary = HasDrift
                ? $"{Drift.Count} 项漂移需要关注"
                : "没有检测到漂移。";
            LastReconciledText = ViewModelFormat.Ago(state.LastReconciledAt);
            RebuildSecretsIfLoaded();
        }

        private void RebuildSecretsIfLoaded()
        {
            var node = GetSelectedNodeConfiguration();
            if (node is not null)
            {
                RebuildSecrets(node);
            }
        }

        private void ApplyLiveState(NetworkStateResponse live)
        {
            ArgumentNullException.ThrowIfNull(live);

            var liveInterfaces = live.Interfaces.ToDictionary(static item => item.Name, StringComparer.Ordinal);
            var liveTunnels = live.Tunnels.ToDictionary(static item => item.Name, StringComparer.Ordinal);

            foreach (var row in Interfaces)
            {
                row.ApplyLive(liveInterfaces.GetValueOrDefault(row.Name));
            }

            foreach (var row in Tunnels)
            {
                row.ApplyLive(liveTunnels.GetValueOrDefault(row.Name));
            }

            LiveInterfaces.Clear();
            foreach (var item in live.Interfaces.OrderBy(static item => item.Name, StringComparer.Ordinal))
            {
                LiveInterfaces.Add(new LiveInterfaceRowViewModel(
                    item,
                    Interfaces.Any(row => string.Equals(row.Name, item.Name, StringComparison.Ordinal))));
            }

            LiveTunnels.Clear();
            foreach (var item in live.Tunnels.OrderBy(static item => item.Name, StringComparer.Ordinal))
            {
                LiveTunnels.Add(new LiveTunnelRowViewModel(
                    item,
                    Tunnels.Any(row => string.Equals(row.Name, item.Name, StringComparison.Ordinal))));
            }

            IsLiveLoaded = true;
            var mismatch = Interfaces.Count(static row => row.HasIssue) + Tunnels.Count(static row => row.HasIssue);
            LiveSummary =
                $"接口 {live.Interfaces.Count} · 隧道 {live.Tunnels.Count} · " +
                (mismatch == 0 ? "期望与实况一致" : $"{mismatch} 项与期望不一致");
        }

        private void ResetLiveState()
        {
            LiveInterfaces.Clear();
            LiveTunnels.Clear();
            Drift.Clear();
            IsLiveLoaded = false;
            HasDrift = false;
            _remoteState = null;
            LiveSummary = IsConnected ? "尚未拉取节点实况。" : "连接 daemon 后可查看节点实况。";
            DriftSummary = "尚未拉取漂移信息。";
            LastReconciledText = ViewModelFormat.Dash;
            ReconcileSummary = "对账由 daemon 后台按 network.reconcileSeconds 周期执行。";
        }

        private NodeConfiguration? GetSelectedNodeConfiguration()
        {
            var snapshot = _project.Snapshot;
            if (snapshot is null || string.IsNullOrWhiteSpace(SelectedNodeName))
            {
                return null;
            }

            return snapshot.Nodes.TryGetValue(SelectedNodeName, out var node) ? node : null;
        }

        private NodeConfiguration? RequireNodeConfiguration()
        {
            var node = GetSelectedNodeConfiguration();
            if (node is null)
            {
                SetError("请先加载项目并选择节点。");
                return null;
            }

            return node;
        }

        private bool CanRefresh()
        {
            return IsConnected && !IsBusy && HasNode;
        }

        private bool CanReconcile()
        {
            return CanRefresh() && _connection.IsSupported(DaemonEndpoints.Reconcile);
        }

        private bool CanEditResourcesCommand()
        {
            return CanEditResources && !IsBusy;
        }

        private bool CanDeleteResourcesCommand()
        {
            return CanEditResourcesCommand();
        }

        private bool CanSaveSecret()
        {
            return CanEditResources &&
                   !IsBusy &&
                   SelectedSecret is not null &&
                   !string.IsNullOrWhiteSpace(SecretValueDraft);
        }

        private bool CanClearSecret()
        {
            return CanEditResources && !IsBusy && SelectedSecret?.HasLocalValue == true;
        }

        private void RefreshCommands()
        {
            RefreshCommand.NotifyCanExecuteChanged();
            ReconcileCommand.NotifyCanExecuteChanged();
            AddInterfaceCommand.NotifyCanExecuteChanged();
            EditInterfaceCommand.NotifyCanExecuteChanged();
            DeleteInterfaceCommand.NotifyCanExecuteChanged();
            AddTunnelCommand.NotifyCanExecuteChanged();
            EditTunnelCommand.NotifyCanExecuteChanged();
            DeleteTunnelCommand.NotifyCanExecuteChanged();
            SaveSecretCommand.NotifyCanExecuteChanged();
            ClearSecretCommand.NotifyCanExecuteChanged();
        }

        private void OnConnectionChanged(object? sender, EventArgs e)
        {
            UpdateConnectionState();
        }

        private void UpdateConnectionState()
        {
            IsConnected = _connection.IsConnected;
            ConnectionSummary = IsConnected
                ? "已连接 " + (string.IsNullOrWhiteSpace(_connection.NodeName) ? "daemon" : _connection.NodeName)
                : "未连接 daemon";
            if (!IsConnected)
            {
                ResetLiveState();
            }

            OnPropertyChanged(nameof(ReconcileButtonLabel));
            RefreshCommands();
        }

        private void OnNodesChanged(object? sender, EventArgs e)
        {
            RebuildDesired();
            RefreshCommands();
        }

        private void SetError(string message)
        {
            ErrorText = message;
            HasError = true;
        }

        private void ClearError()
        {
            ErrorText = string.Empty;
            HasError = false;
        }

        private static string NextId(string prefix, IEnumerable<string> existing)
        {
            var set = new HashSet<string>(existing, StringComparer.Ordinal);
            for (var index = 0; index < 1000; index++)
            {
                var candidate = prefix + index.ToString(CultureInfo.InvariantCulture);
                if (!set.Contains(candidate))
                {
                    return candidate;
                }
            }

            return prefix + "x";
        }
    }
}
