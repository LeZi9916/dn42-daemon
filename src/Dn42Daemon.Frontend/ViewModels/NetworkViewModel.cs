using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// Network resources page: desired interfaces/tunnels/secrets from the project (editable offline)
/// plus the node's live state, drift and a manual reconcile trigger.
/// </summary>
public sealed partial class NetworkViewModel : WorkspaceViewModel, IDisposable
{
    /// <summary>
    /// Backing field that stores the project.
    /// </summary>
    private readonly IProjectService _project;
    /// <summary>
    /// Backing field that stores the connection.
    /// </summary>
    private readonly IConnectionService _connection;
    /// <summary>
    /// Backing field that stores the secret Vault.
    /// </summary>
    private readonly ISecretVault _secretVault;
    /// <summary>
    /// Backing field that stores the editor.
    /// </summary>
    private readonly IResourceEditorService _editor;
    /// <summary>
    /// Backing field that stores the dialogs.
    /// </summary>
    private readonly IDialogService _dialogs;
    /// <summary>
    /// Backing field that stores the remote State.
    /// </summary>
    private StateSnapshot? _remoteState;

    /// <summary>Tracks the project scope that owns the live inventory.</summary>
    private ProjectSnapshot? _liveProject;

    /// <summary>Tracks the active connection target for the live inventory.</summary>
    private string? _liveNodeName;
    /// <summary>
    /// Backing field that stores the is Loading.
    /// </summary>
    private bool _isLoading;

    /// <summary>Suppresses selection side effects while rebuilding the secret list.</summary>
    private bool _rebuildingSecrets;
    /// <summary>
    /// Backing field that stores the disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Backing field for the selected Node Name observable property.
    /// </summary>
    [ObservableProperty]
    private string? _selectedNodeName;

    /// <summary>
    /// Backing field for the is Connected observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isConnected;

    /// <summary>
    /// Backing field for the is Busy observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>
    /// Backing field for the connection Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _connectionSummary = "未连接 daemon";

    /// <summary>
    /// Backing field for the desired Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _desiredSummary = "尚未加载项目。";

    /// <summary>
    /// Backing field for the secret Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _secretSummary = "未引用密钥。";

    /// <summary>
    /// Backing field for the live Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _liveSummary = "尚未拉取节点实况。";

    /// <summary>
    /// Backing field for the drift Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _driftSummary = "尚未拉取漂移信息。";

    /// <summary>
    /// Backing field for the reconcile Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _reconcileSummary = "对账由 daemon 后台按 network.reconcileSeconds 周期执行。";

    /// <summary>
    /// Backing field for the status Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _statusText = "选择节点后可编辑接口、隧道与密钥。";

    /// <summary>
    /// Backing field for the error Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _errorText = string.Empty;

    /// <summary>Feedback displayed beside the local secret editor.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSecretInputError))]
    private string _secretInputError = string.Empty;

    /// <summary>Gets whether validation needs to be displayed.</summary>
    public bool HasSecretInputError => SecretInputError.Length > 0;

    /// <summary>
    /// Backing field for the has Error observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasError;

    /// <summary>
    /// Backing field for the is Live Loaded observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isLiveLoaded;

    /// <summary>
    /// Backing field for the has Drift observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasDrift;

    /// <summary>
    /// Backing field for the last Reconciled Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _lastReconciledText = ViewModelFormat.Dash;

    /// <summary>
    /// Backing field for the selected Secret observable property.
    /// </summary>
    [ObservableProperty]
    private SecretRowViewModel? _selectedSecret;

    /// <summary>
    /// Backing field for the secret Value Draft observable property.
    /// </summary>
    [ObservableProperty]
    private string _secretValueDraft = string.Empty;

    /// <summary>
    /// Backing field for the secret Draft Hint observable property.
    /// </summary>
    [ObservableProperty]
    private string _secretDraftHint = "密钥值只写入本机密钥库（%APPDATA%/Dn42Daemon/secrets），不会保存到项目文件。";

    /// <summary>
    /// Initializes a new instance of the NetworkViewModel class.
    /// </summary>
    /// <param name="project">The project to use.</param>
    /// <param name="connection">The connection.</param>
    /// <param name="secretVault">The secret Vault.</param>
    /// <param name="editor">The editor.</param>
    /// <param name="dialogs">The dialogs.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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

    /// <summary>
    /// Gets or sets the interfaces.
    /// </summary>
    public ObservableCollection<InterfaceRowViewModel> Interfaces { get; } = [];

    /// <summary>
    /// Gets or sets the tunnels.
    /// </summary>
    public ObservableCollection<TunnelRowViewModel> Tunnels { get; } = [];

    /// <summary>
    /// Gets or sets the secrets.
    /// </summary>
    public ObservableCollection<SecretRowViewModel> Secrets { get; } = [];

    /// <summary>
    /// Gets or sets the live Interfaces.
    /// </summary>
    public ObservableCollection<LiveInterfaceRowViewModel> LiveInterfaces { get; } = [];

    /// <summary>
    /// Gets or sets the live Tunnels.
    /// </summary>
    public ObservableCollection<LiveTunnelRowViewModel> LiveTunnels { get; } = [];

    /// <summary>
    /// Gets or sets the drift.
    /// </summary>
    public ObservableCollection<DriftRowViewModel> Drift { get; } = [];

    /// <summary>
    /// Gets a value indicating whether node is available.
    /// </summary>
    public bool HasNode => !string.IsNullOrWhiteSpace(SelectedNodeName);

    /// <summary>
    /// Gets a value indicating whether edit Resources is allowed.
    /// </summary>
    public bool CanEditResources => _project.IsLoaded && HasNode;

    /// <summary>
    /// Gets or sets the reconcile Button Label.
    /// </summary>
    public string ReconcileButtonLabel => _connection.IsSupported(DaemonEndpoints.Reconcile)
        ? "立即对账"
        : "对账需要升级 daemon";

    /// <summary>Loads the desired side from the project snapshot.</summary>
    public void Load(ProjectSnapshot? snapshot)
    {
        if (!ReferenceEquals(_liveProject, snapshot))
        {
            ResetLiveState();
        }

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
        _connection.ConnectionChanged -= OnConnectionChanged;
        _project.NodesChanged -= OnNodesChanged;
    }

    /// <summary>
    /// Refreshes the async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync()
    {
        return RefreshLiveAsync(null, automatic: false, CancellationToken.None);
    }

    /// <summary>Refreshes network telemetry using the round's shared applied state.</summary>
    /// <param name="state">The applied state, if the shared read succeeded.</param>
    /// <param name="automatic">Whether this is a background refresh.</param>
    /// <param name="cancellationToken">Cancels work for an abandoned selection.</param>
    /// <returns>A task that completes when the refresh is finished.</returns>
    internal async Task RefreshLiveAsync(StateSnapshot? state, bool automatic, CancellationToken cancellationToken)
    {
        if (!CanRefresh() || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        var nodeName = SelectedNodeName;
        var project = _project.Snapshot;
        var identity = _connection.ActiveIdentity;
        var tracker = _connection as ITrackedDaemonOperations;
        var target = tracker?.ActiveOperationTarget;
        IsBusy = true;
        ClearError();
        StatusText = "正在拉取 " + nodeName + " 的网络实况 ...";
        try
        {
            if (!automatic)
            {
                state = await _connection.GetStateAsync(cancellationToken);
            }

            if (!IsOriginalTarget() || (state is not null && !string.Equals(state.NodeName, nodeName, StringComparison.Ordinal)))
            {
                return;
            }

            if (state is not null)
            {
                _remoteState = state;
                UpdateRemoteState(state);
            }

            var live = await _connection.GetNetworkStateAsync(cancellationToken);
            if (!IsOriginalTarget())
            {
                return;
            }

            ApplyLiveState(live);
            StatusText = $"已刷新实况（{DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)}）。";
            if (!automatic)
            {
                Notify("网络资源", "已刷新网络实况。");
            }
        }
        catch (Exception exception)
        {
            if (IsOriginalTarget())
            {
                SetError("刷新网络实况失败：" + ConnectionErrors.Describe(exception), notify: !automatic);
                StatusText = "刷新失败，已保留上次数据。";
            }
        }
        finally
        {
            IsBusy = false;
        }

        bool IsOriginalTarget()
        {
            return !cancellationToken.IsCancellationRequested && !_disposed && _connection.IsConnected &&
                   ReferenceEquals(identity, _connection.ActiveIdentity) &&
                   ReferenceEquals(project, _project.Snapshot) &&
                   string.Equals(SelectedNodeName, nodeName, StringComparison.Ordinal) &&
                   string.Equals(_connection.NodeName, nodeName, StringComparison.Ordinal) &&
                   tracker?.ActiveOperationTarget == target;
        }
    }

    /// <summary>
    /// Performs reconcile Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanReconcile))]
    private async Task ReconcileAsync()
    {
        var nodeName = _connection.NodeName;
        var project = _project.Snapshot;
        var tracker = _connection as ITrackedDaemonOperations;
        var target = tracker?.ActiveOperationTarget;
        IsBusy = true;
        ClearError();
        StatusText = "正在触发对账 ...";
        try
        {
            var response = await _connection.ReconcileAsync(CancellationToken.None);
            if (!IsOriginalTarget())
            {
                return;
            }

            if (response.Operation?.State is OperationState.RecoveryRequired or OperationState.RollbackFailed)
            {
                SetError(response.Operation.Error ?? "节点无法确认恢复结果，请在推送页核对操作。");
                StatusText = "节点需要恢复。";
                return;
            }

            if (response.Operation?.State == OperationState.Failed)
            {
                SetError(response.Operation.Error ?? "daemon 未返回对账错误详情。");
                StatusText = "对账失败。";
                return;
            }

            ReconcileSummary = response.Changed
                ? "对账已修复受管漂移：" + ViewModelFormat.Time(response.ReconciledAt)
                : "对账完成：没有发现需要修复的漂移（" + ViewModelFormat.Time(response.ReconciledAt) + "）。";
            if (response.State is not null)
            {
                _remoteState = response.State;
                UpdateRemoteState(response.State);
            }

            var live = await _connection.GetNetworkStateAsync(CancellationToken.None);
            if (IsOriginalTarget())
            {
                ApplyLiveState(live);
                StatusText = "对账完成。";
                Notify("网络资源", StatusText);
            }
        }
        catch (DaemonClientException exception) when (exception.Code == "operation_outcome_unknown")
        {
            if (IsOriginalTarget())
            {
                SetError(ConnectionErrors.Describe(exception));
                StatusText = "对账结果待核对。";
            }
        }
        catch (Exception exception)
        {
            if (IsOriginalTarget())
            {
                SetError("触发对账失败：" + ConnectionErrors.Describe(exception));
                StatusText = "对账失败。";
            }
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }

        bool IsOriginalTarget()
        {
            return ReferenceEquals(project, _project.Snapshot) &&
                   string.Equals(SelectedNodeName, nodeName, StringComparison.Ordinal) &&
                   string.Equals(_connection.NodeName, nodeName, StringComparison.Ordinal) &&
                   (tracker is null || (target is not null && tracker.ActiveOperationTarget == target));
        }
    }

    /// <summary>
    /// Adds the interface Async.
    /// </summary>
    /// <returns>The task.</returns>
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

    /// <summary>
    /// Performs edit Interface Async.
    /// </summary>
    /// <param name="row">The optional row.</param>
    /// <returns>The task.</returns>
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

    /// <summary>
    /// Performs delete Interface Async.
    /// </summary>
    /// <param name="row">The optional row.</param>
    /// <returns>The task.</returns>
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

    /// <summary>
    /// Adds the tunnel Async.
    /// </summary>
    /// <returns>The task.</returns>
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

    /// <summary>
    /// Performs edit Tunnel Async.
    /// </summary>
    /// <param name="row">The optional row.</param>
    /// <returns>The task.</returns>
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

    /// <summary>
    /// Performs delete Tunnel Async.
    /// </summary>
    /// <param name="row">The optional row.</param>
    /// <returns>The task.</returns>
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

    /// <summary>
    /// Saves the secret.
    /// </summary>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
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
            SecretInputError = "密钥值不能为空。";
            return;
        }

        try
        {
            _secretVault.SetValue(node.Name, secretId, SecretValueDraft);
            SecretValueDraft = string.Empty;
            ClearError();
            StatusText = $"已保存密钥“{secretId}”到本地密钥库。";
            Notify("网络资源", StatusText);
            RebuildSecrets(node);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            SetError("保存密钥失败：" + exception.Message);
        }

        RefreshCommands();
    }

    /// <summary>
    /// Clears the secret Async.
    /// </summary>
    /// <returns>The task.</returns>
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
        Notify("网络资源", StatusText);
        RebuildSecrets(node);
        RefreshCommands();
    }

    /// <summary>
    /// Handles the selected Node Name Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnSelectedNodeNameChanged(string? value)
    {
        OnPropertyChanged(nameof(HasNode));
        OnPropertyChanged(nameof(CanEditResources));
        SelectedSecret = null;
        SecretValueDraft = string.Empty;
        ResetLiveState();
        if (_isLoading)
        {
            return;
        }

        RebuildDesired();
        RefreshCommands();
    }

    /// <summary>
    /// Handles the selected Secret Changed event or notification.
    /// </summary>
    /// <param name="oldValue">The previous secret selection.</param>
    /// <param name="newValue">The new secret selection.</param>
    partial void OnSelectedSecretChanged(SecretRowViewModel? oldValue, SecretRowViewModel? newValue)
    {
        if (!_rebuildingSecrets && oldValue?.SecretId != newValue?.SecretId)
        {
            SecretValueDraft = string.Empty;
        }

        RefreshCommands();
    }

    /// <summary>
    /// Handles the secret Value Draft Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnSecretValueDraftChanged(string value)
    {
        RefreshCommands();
    }

    /// <summary>
    /// Handles the is Busy Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnIsBusyChanged(bool value)
    {
        RefreshCommands();
    }

    /// <summary>
    /// Performs rebuild Desired.
    /// </summary>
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
            var row = new InterfaceRowViewModel(item, EditInterfaceAsync, DeleteInterfaceAsync);
            row.PropertyChanged += OnResourceSelectionChanged;
            Interfaces.Add(row);
        }

        foreach (var item in node.Tunnels.OrderBy(static item => item.Name, StringComparer.Ordinal))
        {
            var row = new TunnelRowViewModel(item, EditTunnelAsync, DeleteTunnelAsync);
            row.PropertyChanged += OnResourceSelectionChanged;
            Tunnels.Add(row);
        }

        DesiredSummary =
            $"接口 {node.Interfaces.Count} · 隧道 {node.Tunnels.Count} · 自动启动接口 {node.Interfaces.Count(static item => item.AutoStart && item.DesiredState != DesiredPresence.Absent)}";
        RebuildSecrets(node);
        if (_liveState is { } live)
        {
            ApplyLiveState(live);
        }
    }

    /// <summary>
    /// Performs rebuild Secrets.
    /// </summary>
    /// <param name="node">The node to process.</param>
    private void RebuildSecrets(NodeConfiguration node)
    {
        var selectedId = SelectedSecret?.SecretId;
        var rows = new List<SecretRowViewModel>();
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
            rows.Add(new SecretRowViewModel(id, localFingerprint, remoteById.GetValueOrDefault(id)));
        }

        if (!Secrets.Select(DescribeSecret).SequenceEqual(rows.Select(DescribeSecret)))
        {
            _rebuildingSecrets = true;
            try
            {
                Secrets.Clear();
                foreach (var row in rows)
                {
                    Secrets.Add(row);
                }

                var selected = Secrets.FirstOrDefault(row => row.SecretId == selectedId);
                if (selected is null)
                {
                    SecretValueDraft = string.Empty;
                }

                SelectedSecret = selected ?? Secrets.FirstOrDefault();
            }
            finally
            {
                _rebuildingSecrets = false;
            }
        }
        var missing = Secrets.Count(static row => row.HasIssue);
        SecretSummary = referenced.Count == 0
            ? "未引用密钥。"
            : missing == 0
                ? $"引用 {referenced.Count} 个密钥，前置检查通过。"
                : $"引用 {referenced.Count} 个密钥，其中 {missing} 个缺少值（推送会被拒绝）。";
        OnPropertyChanged(nameof(CanEditResources));
    }

    /// <summary>Returns the values that determine how the secret row is presented.</summary>
    /// <param name="row">The secret row to compare.</param>
    /// <returns>The secret reference and its displayed fingerprint status.</returns>
    private static (string Id, string? Local, string Remote, string Status) DescribeSecret(SecretRowViewModel row)
    {
        return (row.SecretId, row.LocalFingerprint, row.RemoteFingerprintLabel, row.SourceLabel);
    }

    /// <summary>
    /// Applies the resources.
    /// </summary>
    /// <param name="node">The node to process.</param>
    /// <param name="interfaces">The interfaces.</param>
    /// <param name="tunnels">The tunnels.</param>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    /// <param name="status">An optional success message specific to the operation.</param>
    /// <exception cref="InvalidOperationException">Thrown when the object is in an invalid state for the operation.</exception>
    private void ApplyResources(
        NodeConfiguration node,
        IReadOnlyList<InterfaceDesired> interfaces,
        IReadOnlyList<TunnelDesired> tunnels,
        string? status = null)
    {
        try
        {
            _project.UpdateNodeResources(node.Name, interfaces, tunnels);
            ClearError();
            StatusText = status ?? $"已更新 {node.Name} 的期望资源（保存项目后写入磁盘）。";
            Notify("网络资源", StatusText);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            SetError("更新网络资源失败：" + exception.Message);
            StatusText = "更新失败。";
        }

        RefreshCommands();
    }

    /// <summary>
    /// Updates the remote State.
    /// </summary>
    /// <param name="state">The state.</param>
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

    /// <summary>
    /// Performs rebuild Secrets If Loaded.
    /// </summary>
    private void RebuildSecretsIfLoaded()
    {
        var node = GetSelectedNodeConfiguration();
        if (node is not null)
        {
            RebuildSecrets(node);
        }
    }

    /// <summary>
    /// Applies the live State.
    /// </summary>
    /// <param name="live">The live.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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

        var projectNames = Interfaces.Select(static row => row.Name)
            .Concat(Tunnels.Select(static row => row.Name)).ToHashSet(StringComparer.Ordinal);

        var selectedInterfaces = LiveInterfaces.Where(static row => row.IsSelected)
            .Select(static row => row.Name).ToHashSet(StringComparer.Ordinal);
        var selectedTunnels = LiveTunnels.Where(static row => row.IsSelected)
            .Select(static row => row.Name).ToHashSet(StringComparer.Ordinal);
        LiveInterfaces.Clear();
        foreach (var item in live.Interfaces.OrderBy(static item => item.Name, StringComparer.Ordinal))
        {
            var inProject = projectNames.Contains(item.Name);
            var row = new LiveInterfaceRowViewModel(
                item, inProject, GetInterfaceImportIssue(item, inProject, liveTunnels.ContainsKey(item.Name)));
            row.IsSelected = row.CanImport && selectedInterfaces.Contains(item.Name);
            row.PropertyChanged += OnResourceSelectionChanged;
            LiveInterfaces.Add(row);
        }

        LiveTunnels.Clear();
        foreach (var item in live.Tunnels.OrderBy(static item => item.Name, StringComparer.Ordinal))
        {
            var inProject = projectNames.Contains(item.Name);
            var row = new LiveTunnelRowViewModel(item, inProject, GetTunnelImportIssue(item, inProject));
            row.IsSelected = row.CanImport && selectedTunnels.Contains(item.Name);
            row.PropertyChanged += OnResourceSelectionChanged;
            LiveTunnels.Add(row);
        }

        _liveState = live;
        _liveProject = _project.Snapshot;
        _liveNodeName = SelectedNodeName;
        IsLiveLoaded = true;
        var mismatch = Interfaces.Count(static row => row.HasIssue) + Tunnels.Count(static row => row.HasIssue);
        LiveSummary =
            $"接口 {live.Interfaces.Count} · 隧道 {live.Tunnels.Count} · " +
            (mismatch == 0 ? "期望与实况一致" : $"{mismatch} 项与期望不一致");
    }

    /// <summary>
    /// Resets the live State.
    /// </summary>
    private void ResetLiveState()
    {
        _liveState = null;
        _liveProject = null;
        _liveNodeName = null;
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

    /// <summary>
    /// Gets the selected Node Configuration.
    /// </summary>
    /// <returns>The resulting node Configuration, or `null` when unavailable.</returns>
    private NodeConfiguration? GetSelectedNodeConfiguration()
    {
        var snapshot = _project.Snapshot;
        if (snapshot is null || string.IsNullOrWhiteSpace(SelectedNodeName))
        {
            return null;
        }

        return snapshot.Nodes.TryGetValue(SelectedNodeName, out var node) ? node : null;
    }

    /// <summary>
    /// Performs require Node Configuration.
    /// </summary>
    /// <returns>The resulting node Configuration, or `null` when unavailable.</returns>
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

    /// <summary>
    /// Determines whether refresh.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanRefresh()
    {
        return IsConnected && !IsBusy && HasNode &&
               string.Equals(SelectedNodeName, _connection.NodeName, StringComparison.Ordinal);
    }

    /// <summary>
    /// Determines whether reconcile.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanReconcile()
    {
        return CanRefresh() && _connection.IsSupported(DaemonEndpoints.Reconcile);
    }

    /// <summary>
    /// Determines whether edit Resources Command.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanEditResourcesCommand()
    {
        return CanEditResources && !IsBusy;
    }

    /// <summary>
    /// Determines whether delete Resources Command.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanDeleteResourcesCommand()
    {
        return CanEditResourcesCommand();
    }

    /// <summary>
    /// Determines whether save Secret.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanSaveSecret()
    {
        return CanEditResources &&
               !IsBusy &&
               SelectedSecret is not null &&
               !string.IsNullOrWhiteSpace(SecretValueDraft);
    }

    /// <summary>
    /// Determines whether clear Secret.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanClearSecret()
    {
        return CanEditResources && !IsBusy && SelectedSecret?.HasLocalValue == true;
    }

    /// <summary>
    /// Refreshes the commands.
    /// </summary>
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
        RefreshResourceActionCommands();
    }

    /// <summary>
    /// Handles the connection Changed event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnConnectionChanged(object? sender, EventArgs e)
    {
        UpdateConnectionState();
    }

    /// <summary>
    /// Updates the connection State.
    /// </summary>
    private void UpdateConnectionState()
    {
        IsConnected = _connection.IsConnected;
        ConnectionSummary = IsConnected
            ? "已连接 " + (string.IsNullOrWhiteSpace(_connection.NodeName) ? "daemon" : _connection.NodeName)
            : "未连接 daemon";
        if (!IsConnected || (_liveNodeName is not null &&
                             !string.Equals(_liveNodeName, _connection.NodeName, StringComparison.Ordinal)))
        {
            ResetLiveState();
        }

        OnPropertyChanged(nameof(ReconcileButtonLabel));
        RefreshCommands();
    }

    /// <summary>
    /// Handles the nodes Changed event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnNodesChanged(object? sender, EventArgs e)
    {
        RebuildDesired();
        RefreshCommands();
    }

    /// <summary>
    /// Sets the error.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="notify">Whether to publish a notification for the error.</param>
    private void SetError(string message, bool notify = true)
    {
        ErrorText = message;
        if (notify)
        {
            Notify("网络资源", message, NotificationSeverity.Error);
        }
        HasError = true;
    }

    /// <summary>
    /// Clears the error.
    /// </summary>
    private void ClearError()
    {
        ErrorText = string.Empty;
        SecretInputError = string.Empty;
        HasError = false;
    }

    /// <summary>
    /// Performs next Id.
    /// </summary>
    /// <param name="prefix">The prefix.</param>
    /// <param name="existing">The existing.</param>
    /// <returns>The string.</returns>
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
