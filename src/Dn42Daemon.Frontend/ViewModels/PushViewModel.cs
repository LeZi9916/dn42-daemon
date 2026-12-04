using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// View model that manages push state and user interactions.
/// </summary>
public sealed partial class PushViewModel : WorkspaceViewModel, IDisposable
{
    /// <summary>
    /// Backing field that stores the connection.
    /// </summary>
    private readonly IDaemonConnection _connection;
    /// <summary>
    /// Backing field that stores the multi Node.
    /// </summary>
    private readonly IMultiNodeConnection? _multiNode;

    /// <summary>Tracks the original identities of unresolved remote writes.</summary>
    private readonly ITrackedDaemonOperations? _operationTracking;

    /// <summary>The last verified target bound to the selected node's displayed state.</summary>
    private DaemonOperationTarget? _lastActiveTarget;

    /// <summary>The verified target that reported the pending confirmation.</summary>
    private DaemonOperationTarget? _pendingTarget;
    /// <summary>
    /// Backing field that stores the secret Vault.
    /// </summary>
    private readonly ISecretVault _secretVault;
    /// <summary>
    /// Backing field that stores the increment Explanation.
    /// </summary>
    private readonly string _incrementExplanation =
        "增量：只上传缺失/变化的 blob。远端已存在的 SHA-256 内容不会重复传输，descriptor 仍然完整下发以描述期望状态。";
    /// <summary>
    /// Backing field that stores the snapshot.
    /// </summary>
    private ProjectSnapshot? _snapshot;
    /// <summary>
    /// Backing field that stores the remote State.
    /// </summary>
    private StateSnapshot? _remoteState;
    /// <summary>
    /// Backing field that stores the pending Operation Id.
    /// </summary>
    private string? _pendingOperationId;
    /// <summary>
    /// Backing field that stores the pending Deadline.
    /// </summary>
    private DateTimeOffset _pendingDeadline;
    /// <summary>
    /// Backing field that stores the countdown.
    /// </summary>
    private CancellationTokenSource? _countdown;
    /// <summary>
    /// Backing field that stores the is Loading Project.
    /// </summary>
    private bool _isLoadingProject;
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
    /// Backing field for the node Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _nodeSummary = "尚未加载项目。";

    /// <summary>
    /// Backing field for the increment Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _incrementSummary = "尚未拉取远端状态：首次推送会上传全部 blob。";

    /// <summary>
    /// Backing field for the generation Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _generationText = "—";

    /// <summary>
    /// Backing field for the base Generation Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _baseGenerationText = "0";

    /// <summary>
    /// Backing field for the remote Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _remoteSummary = "尚未拉取远端状态。";

    /// <summary>
    /// Backing field for the remote Detail observable property.
    /// </summary>
    [ObservableProperty]
    private string _remoteDetail = "拉取状态后可看到当前代次、上次应用与漂移信息。";

    /// <summary>
    /// Backing field for the is Remote Loaded observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isRemoteLoaded;

    /// <summary>
    /// Backing field for the plan Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _planSummary = "尚未生成计划。";

    /// <summary>
    /// Backing field for the has Plan observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasPlan;

    /// <summary>
    /// Backing field for the plan Changed observable property.
    /// </summary>
    [ObservableProperty]
    private bool _planChanged;

    /// <summary>
    /// Backing field for the plan Requires Confirmation observable property.
    /// </summary>
    [ObservableProperty]
    private bool _planRequiresConfirmation;

    /// <summary>
    /// Backing field for the plan Warnings observable property.
    /// </summary>
    [ObservableProperty]
    private string _planWarnings = string.Empty;

    /// <summary>
    /// Backing field for the has Plan Warnings observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasPlanWarnings;

    /// <summary>
    /// Backing field for the validation Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _validationSummary = "尚未校验。";

    /// <summary>
    /// Backing field for the has Validation observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasValidation;

    /// <summary>
    /// Backing field for the validation Valid observable property.
    /// </summary>
    [ObservableProperty]
    private bool _validationValid;

    /// <summary>
    /// Backing field for the operation Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _operationSummary = "尚未执行操作。";

    /// <summary>
    /// Backing field for the operation State Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _operationStateText = "—";

    /// <summary>
    /// Backing field for the operation Progress observable property.
    /// </summary>
    [ObservableProperty]
    private int _operationProgress;

    /// <summary>
    /// Backing field for the operation Error observable property.
    /// </summary>
    [ObservableProperty]
    private string _operationError = string.Empty;

    /// <summary>The ID to query if an apply was interrupted after submission.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnknownOperation))]
    private string _unknownOperationId = string.Empty;

    /// <summary>The operation selected for an original-target status query.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(QueryTrackedOperationCommand))]
    private TrackedDaemonOperation? _selectedTrackedOperation;

    /// <summary>Gets whether an interrupted operation needs to be checked after reconnecting.</summary>
    public bool HasUnknownOperation => UnknownOperationId.Length > 0 && !HasTrackedOperations;

    /// <summary>Gets whether the verified target has persistent recovery records.</summary>
    public bool HasTrackedOperations => TrackedOperations.Count > 0;

    /// <summary>
    /// Backing field for the has Operation Error observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasOperationError;

    /// <summary>
    /// Backing field for the has Pending Confirmation observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasPendingConfirmation;

    /// <summary>
    /// Backing field for the pending Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _pendingSummary = string.Empty;

    /// <summary>
    /// Backing field for the countdown Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _countdownText = string.Empty;

    /// <summary>
    /// Backing field for the remaining Seconds observable property.
    /// </summary>
    [ObservableProperty]
    private int _remainingSeconds;

    /// <summary>
    /// Backing field for the is Countdown Expired observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isCountdownExpired;

    /// <summary>
    /// Backing field for the status Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _statusText = "先在“连接 daemon”页面建立连接，然后拉取状态。";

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
    /// Backing field for the secret Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _secretSummary = "未引用密钥。";

    /// <summary>
    /// Backing field for the manifest Warnings observable property.
    /// </summary>
    [ObservableProperty]
    private string _manifestWarnings = string.Empty;

    /// <summary>
    /// Backing field for the has Manifest Warnings observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasManifestWarnings;

    /// <summary>
    /// Commit-confirm window override in seconds. "0" keeps the daemon default
    /// (<c>network.commitConfirmSeconds</c>).
    /// </summary>
    [ObservableProperty]
    private string _commitConfirmSeconds = "0";

    /// <summary>
    /// Suppresses the daemon's "destructive operation while AllowDangerous is not set" warning.
    /// It never bypasses generation or validation checks.
    /// </summary>
    [ObservableProperty]
    private bool _allowDangerous;

    /// <summary>
    /// Initializes a new instance of the PushViewModel class.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="secretVault">The secret Vault.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public PushViewModel(IDaemonConnection connection, ISecretVault secretVault)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(secretVault);

        _connection = connection;
        _secretVault = secretVault;
        _multiNode = connection as IMultiNodeConnection;
        _operationTracking = connection as ITrackedDaemonOperations;
        if (_operationTracking is not null)
        {
            _operationTracking.TrackedOperationsChanged += OnTrackedOperationsChanged;
        }

        _connection.ConnectionChanged += OnConnectionChanged;
        UpdateConnectionState();
    }

    /// <summary>Stores the outcome of the last configuration synchronization check.</summary>
    [ObservableProperty]
    private string _configurationSyncText = string.Empty;

    /// <summary>
    /// Gets or sets the node Names.
    /// </summary>
    public ObservableCollection<string> NodeNames { get; } = [];

    /// <summary>Gets the unresolved operations for the verified active node.</summary>
    public ObservableCollection<TrackedDaemonOperation> TrackedOperations { get; } = [];

    /// <summary>
    /// Gets or sets the plan Operations.
    /// </summary>
    public ObservableCollection<PlanOperationItem> PlanOperations { get; } = [];

    /// <summary>
    /// Gets or sets the validation Messages.
    /// </summary>
    public ObservableCollection<ValidationItem> ValidationMessages { get; } = [];

    /// <summary>Requests an editor for the validated node, block ID, source line, and optional byte column.</summary>
    internal event Func<string, string, int, int?, Task<bool>>? OpenValidationBlockRequested;

    /// <summary>
    /// Gets a value indicating whether node is available.
    /// </summary>
    public bool HasNode => _snapshot is not null && !string.IsNullOrWhiteSpace(SelectedNodeName);

    /// <summary>
    /// Gets or sets the increment Explanation.
    /// </summary>
    public string IncrementExplanation => _incrementExplanation;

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

        ResetForNode();
        UpdateConnectionState();
        OnPropertyChanged(nameof(HasNode));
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
        if (_operationTracking is not null)
        {
            _operationTracking.TrackedOperationsChanged -= OnTrackedOperationsChanged;
        }

        StopCountdown();
    }

    /// <summary>
    /// Performs pull State Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanPull))]
    private async Task PullStateAsync()
    {
        if (!TryGetNodeName(out var nodeName))
        {
            return;
        }

        var target = _snapshot;
        IsBusy = true;
        ClearError();
        StatusText = "正在拉取 " + nodeName + " 的远端状态 ...";
        try
        {
            var state = await _connection.GetStateAsync(CancellationToken.None);
            if (!IsCurrentTarget(target, nodeName))
            {
                return;
            }

            ApplyPulledState(state);
            if (state.Pending is null)
            {
                Notify("推送部署", StatusText);
            }
        }
        catch (Exception exception)
        {
            SetError("拉取状态失败：" + ConnectionErrors.Describe(exception));
            StatusText = "拉取状态失败。";
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }
    }

    /// <summary>Updates deployment state and confirmation controls during a background refresh.</summary>
    /// <param name="state">The applied state for the selected node.</param>
    internal void RefreshRemoteState(StateSnapshot state)
    {
        if (!_disposed && CanPull() && string.Equals(state.NodeName, SelectedNodeName, StringComparison.Ordinal))
        {
            ApplyPulledState(state, automatic: true);
        }
    }

    /// <summary>Applies a state read without changing the current plan or operation receipt.</summary>
    /// <param name="state">The state returned by the daemon.</param>
    /// <param name="automatic">Whether to keep the last action message if the generation is unchanged.</param>
    private void ApplyPulledState(StateSnapshot state, bool automatic = false)
    {
        var generationChanged = _remoteState?.CurrentGeneration != state.CurrentGeneration ||
            _remoteState?.CurrentGenerationId != state.CurrentGenerationId;
        var pendingChanged = _pendingOperationId != state.Pending?.OperationId ||
            (state.Pending is { } confirmation && confirmation.Deadline != _pendingDeadline);
        if (_remoteState is not null && generationChanged)
        {
            HasPlan = false;
            PlanOperations.Clear();
            PlanSummary = "远端代次已更新，请重新生成计划。";
            HasPlanWarnings = false;
            HasValidation = false;
            ValidationMessages.Clear();
            ValidationSummary = "远端代次已更新，请重新校验。";
        }

        _remoteState = state;
        UpdateRemoteState();
        if (pendingChanged)
        {
            if (state.Pending is { } pending)
            {
                StartCountdown(pending);
            }
            else
            {
                StopCountdown();
            }
        }

        if (!automatic || generationChanged || pendingChanged)
        {
            StatusText = state.Pending is null
                ? $"已拉取 {state.NodeName} 状态：当前代次 {state.CurrentGeneration}。"
                : "已拉取状态：存在待确认操作，请尽快确认或回滚。";
        }
    }

    /// <summary>
    /// Validates the async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ValidateAsync()
    {
        if (!TryBuildManifest(out var build) || build is null)
        {
            return;
        }

        var snapshot = _snapshot;
        var nodeBlocks = snapshot?.NodeBlocks.GetValueOrDefault(build.Manifest.NodeName)?.Blocks;
        var blockTitles = snapshot?.GlobalBlocks.Blocks.Concat(nodeBlocks ?? [])
            .ToDictionary(static block => block.Id, static block => block.Title, StringComparer.Ordinal);

        IsBusy = true;
        ClearError();
        StatusText = "正在校验推送清单 ...";
        try
        {
            var response = await _connection.ValidateAsync(build.Manifest, CancellationToken.None);
            if (!ReferenceEquals(snapshot, _snapshot) || SelectedNodeName != build.Manifest.NodeName)
            {
                return;
            }

            ValidationMessages.Clear();
            foreach (var message in response.Messages)
            {
                ValidationMessages.Add(new ValidationItem(message, blockTitles));
            }

            HasValidation = true;
            ValidationValid = response.Valid;
            var errors = response.Messages.Count(static message => string.Equals(message.Severity, "Error", StringComparison.OrdinalIgnoreCase));
            var warnings = response.Messages.Count - errors;
            ValidationSummary = response.Valid
                ? $"校验通过：{errors} 个错误 · {warnings} 个提示 · bird.conf {ShortHash(response.GeneratedBirdConfHash)}"
                : $"校验未通过：{errors} 个错误 · {warnings} 个提示";
            StatusText = response.Valid ? "校验通过，可以生成计划。" : "校验未通过，请先修正错误。";
            Notify("推送部署", StatusText, response.Valid ? NotificationSeverity.Success : NotificationSeverity.Warning);
        }
        catch (Exception exception)
        {
            SetError("校验失败：" + ConnectionErrors.Describe(exception));
            StatusText = "校验失败。";
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }
    }

    /// <summary>Opens the editor at a configuration error from the current validation results.</summary>
    /// <param name="item">The activated error row.</param>
    /// <returns>A task that completes when the editor closes.</returns>
    [RelayCommand]
    private async Task OpenValidationErrorAsync(ValidationItem? item)
    {
        if (item is not { IsError: true, BlockLocation: { } location } ||
            !ValidationMessages.Contains(item) || SelectedNodeName is not { } nodeName ||
            OpenValidationBlockRequested is not { } openBlock)
        {
            return;
        }

        try
        {
            if (!await openBlock(nodeName, location.BlockId, location.Line, location.ByteColumn))
            {
                SetError($"找不到配置块“{location.BlockId}”，请重新校验。");
            }
        }
        catch (Exception exception)
        {
            SetError("打开配置块编辑器失败：" + exception.Message);
        }
    }

    /// <summary>
    /// Performs plan Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanPush))]
    private async Task PlanAsync()
    {
        if (!TryBuildManifest(out var build) || build is null)
        {
            return;
        }

        IsBusy = true;
        ClearError();
        StatusText = "正在生成计划 ...";
        try
        {
            var plan = await _connection.PlanAsync(build.Manifest, CancellationToken.None);
            PlanOperations.Clear();
            foreach (var operation in plan.Operations)
            {
                PlanOperations.Add(new PlanOperationItem(operation));
            }

            HasPlan = true;
            PlanChanged = plan.Changed;
            PlanRequiresConfirmation = plan.RequiresConfirmation;
            PlanWarnings = plan.Warnings.Count == 0 ? string.Empty : string.Join(Environment.NewLine, plan.Warnings);
            HasPlanWarnings = plan.Warnings.Count > 0;
            PlanSummary = plan.Changed
                ? $"计划：{plan.Operations.Count} 项变更 · 预计传输 {FormatBytes(plan.EstimatedBytes)} · 配置块变更 {plan.BlocksChanged} · bird.conf {(plan.BirdConfChanged ? "将更新" : "无变化")}"
                : "计划：远端已是最新，无需变更。";
            StatusText = plan.RequiresConfirmation
                ? "计划已生成：应用后需要在确认窗口内点击“确认”，否则会自动回滚。"
                : "计划已生成，可以应用。";
            Notify("推送部署", StatusText);
        }
        catch (Exception exception)
        {
            SetError("生成计划失败：" + ConnectionErrors.Describe(exception));
            StatusText = "生成计划失败。";
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }
    }

    /// <summary>
    /// Applies the async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private async Task ApplyAsync()
    {
        if (!TryBuildManifest(out var build) || build is null)
        {
            return;
        }

        var target = _snapshot;
        var verifiedTarget = _operationTracking?.ActiveOperationTarget;
        IsBusy = true;
        ClearError();
        StatusText = $"正在应用（base generation {build.Manifest.BaseGeneration.ToString(CultureInfo.InvariantCulture)}）...";
        try
        {
            var operation = await _connection.ApplyAsync(build.Manifest, CancellationToken.None);
            if (!IsCurrentTarget(target, build.Manifest.NodeName, verifiedTarget))
            {
                return;
            }
            UpdateOperation(operation);
            if (operation.State is OperationState.Failed or OperationState.RollbackFailed or OperationState.RecoveryRequired)
            {
                StopCountdown();
                SetError("应用失败：" + (string.IsNullOrWhiteSpace(operation.Error) ? "daemon 未返回错误详情。" : operation.Error));
                StatusText = operation.State == OperationState.RecoveryRequired ? "节点需要恢复。" : "应用失败。";
            }
            else if (operation.Result?.Pending is not null)
            {
                StartCountdown(operation.Result.Pending);
                StatusText = "已提交变更，正在等待确认；超时未确认会自动回滚。";
                Notify("推送部署", StatusText, NotificationSeverity.Warning);
            }
            else if (operation.State == OperationState.AwaitingConfirmation)
            {
                SetError("daemon 要求二次确认，但没有返回确认信息。请重新拉取状态查看待确认操作。");
                StatusText = "应用结果不完整。";
            }
            else
            {
                StopCountdown();
                if (operation.State == OperationState.Succeeded && operation.Result is { Changed: false } result)
                {
                    if (result.State is { } reported && _remoteState is { } loaded &&
                        string.Equals(reported.NodeName, build.Manifest.NodeName, StringComparison.Ordinal) &&
                        loaded.CurrentGeneration == reported.CurrentGeneration &&
                        string.Equals(loaded.CurrentGenerationId, reported.CurrentGenerationId, StringComparison.Ordinal))
                    {
                        StatusText = $"无变更：{reported.NodeName} 当前代次 {reported.CurrentGeneration}。";
                        Notify("推送部署", StatusText);
                    }
                    else
                    {
                        await RefreshStateAsync("无变更");
                    }
                }
                else
                {
                    await RefreshStateAsync("应用完成");
                }
            }
        }
        catch (DaemonClientException exception) when (exception.Code == "operation_outcome_unknown")
        {
            ShowUnknownOutcome(target, build.Manifest.NodeName, verifiedTarget, exception, "应用");
        }
        catch (Exception exception)
        {
            if (IsCurrentTarget(target, build.Manifest.NodeName, verifiedTarget))
            {
                SetError("应用失败：" + ConnectionErrors.Describe(exception));
                StatusText = "应用失败。";
            }
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }
    }

    /// <summary>
    /// Performs batch Push Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanBatchPush))]
    private async Task BatchPushAsync()
    {
        if (_snapshot is null || _multiNode is null)
        {
            return;
        }

        var snapshot = _snapshot;
        var connected = _multiNode.ConnectedNodeNames;
        var targets = snapshot.Project.Nodes
            .Where(node => connected.Contains(node, StringComparer.Ordinal))
            .ToList();
        if (targets.Count == 0)
        {
            SetError("没有已连接的节点可批量推送。请先在“连接 daemon”页面连接至少一个节点。");
            return;
        }

        IsBusy = true;
        ClearError();
        var summary = new List<string>();
        var hadFailure = false;
        try
        {
            foreach (var node in targets)
            {
                try
                {
                    var profile = _multiNode.ConnectedProfile(node);
                    if (!IsBatchTargetCurrent(snapshot, node, profile))
                    {
                        return;
                    }

                    StatusText = $"正在批量推送 {node} ...";
                    var state = await _multiNode.GetStateAsync(node, CancellationToken.None);
                    if (!IsBatchTargetCurrent(snapshot, node, profile))
                    {
                        return;
                    }

                    var build = ApplyManifestBuilder.Build(
                        snapshot,
                        node,
                        state,
                        _secretVault,
                        BuildOptions());
                    if (!IsBatchTargetCurrent(snapshot, node, profile))
                    {
                        return;
                    }

                    var operation = await _multiNode.ApplyAsync(node, build.Manifest, CancellationToken.None);
                    if (!IsBatchTargetCurrent(snapshot, node, profile))
                    {
                        return;
                    }

                    if (operation.State is OperationState.Failed or OperationState.RollbackFailed or OperationState.RecoveryRequired)
                    {
                        hadFailure = true;
                        summary.Add($"{node}: 失败 ({operation.Error ?? operation.State.ToString()})");
                    }
                    else if (operation.State == OperationState.Succeeded && operation.Result is { Changed: false })
                    {
                        summary.Add($"{node}: 无变更");
                    }
                    else
                    {
                        summary.Add($"{node}: {operation.State}");
                    }
                }
                catch (Exception exception)
                {
                    hadFailure = true;
                    summary.Add($"{node}: {ConnectionErrors.Describe(exception)}");
                }
            }

            StatusText = "批量推送完成：" + string.Join("；", summary);
            if (hadFailure)
            {
                SetError(StatusText);
            }
            else
            {
                Notify("推送部署", StatusText);
            }
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }
    }

    /// <summary>
    /// Performs confirm Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanConfirmOrRollback))]
    private async Task ConfirmAsync()
    {
        if (string.IsNullOrWhiteSpace(_pendingOperationId))
        {
            SetError("当前没有待确认的操作。请重新拉取状态。");
            return;
        }

        var operationId = _pendingOperationId;
        var nodeName = _connection.NodeName;
        var target = _snapshot;
        var verifiedTarget = _pendingTarget;
        if (!IsCurrentTarget(target, nodeName, verifiedTarget))
        {
            return;
        }

        IsBusy = true;
        ClearError();
        StatusText = "正在提交确认 ...";
        try
        {
            var operation = await _connection.ConfirmAsync(operationId, CancellationToken.None);
            if (!IsCurrentTarget(target, nodeName, verifiedTarget))
            {
                return;
            }

            UpdateOperation(operation);
            if (operation.State is OperationState.Failed or OperationState.RollbackFailed or OperationState.RecoveryRequired)
            {
                StopCountdown();
                SetError("确认失败：" + (string.IsNullOrWhiteSpace(operation.Error) ? "daemon 未返回错误详情。" : operation.Error));
                StatusText = operation.State == OperationState.RecoveryRequired ? "节点需要恢复。" : "确认失败。";
            }
            else if (operation.State == OperationState.AwaitingConfirmation)
            {
                StatusText = "daemon 仍在等待确认，请稍后重试。";
                Notify("推送部署", StatusText, NotificationSeverity.Warning);
            }
            else
            {
                StopCountdown();
                await RefreshStateAsync("确认完成");
            }
        }
        catch (DaemonClientException exception) when (exception.Code == "operation_outcome_unknown")
        {
            ShowUnknownOutcome(target, nodeName, verifiedTarget, exception, "确认");
        }
        catch (Exception exception)
        {
            if (IsCurrentTarget(target, nodeName, verifiedTarget))
            {
                SetError("确认失败：" + ConnectionErrors.Describe(exception));
                StatusText = "确认失败。";
            }
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }
    }

    /// <summary>
    /// Performs rollback Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanConfirmOrRollback))]
    private async Task RollbackAsync()
    {
        if (string.IsNullOrWhiteSpace(_pendingOperationId))
        {
            SetError("当前没有可回滚的操作。请重新拉取状态。");
            return;
        }

        var operationId = _pendingOperationId;
        var nodeName = _connection.NodeName;
        var target = _snapshot;
        var verifiedTarget = _pendingTarget;
        if (!IsCurrentTarget(target, nodeName, verifiedTarget))
        {
            return;
        }

        IsBusy = true;
        ClearError();
        StatusText = "正在回滚 ...";
        try
        {
            var operation = await _connection.RollbackAsync(operationId, CancellationToken.None);
            if (!IsCurrentTarget(target, nodeName, verifiedTarget))
            {
                return;
            }

            UpdateOperation(operation);
            StopCountdown();
            if (operation.State is OperationState.Failed or OperationState.RollbackFailed or OperationState.RecoveryRequired)
            {
                SetError("回滚失败：" + (string.IsNullOrWhiteSpace(operation.Error) ? "请检查节点状态后手动处理。" : operation.Error));
                StatusText = operation.State == OperationState.RecoveryRequired ? "节点需要恢复。" : "回滚失败。";
            }
            else
            {
                await RefreshStateAsync("回滚完成");
            }
        }
        catch (DaemonClientException exception) when (exception.Code == "operation_outcome_unknown")
        {
            ShowUnknownOutcome(target, nodeName, verifiedTarget, exception, "回滚");
        }
        catch (Exception exception)
        {
            if (IsCurrentTarget(target, nodeName, verifiedTarget))
            {
                SetError("回滚失败：" + ConnectionErrors.Describe(exception));
                StatusText = "回滚失败。";
            }
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }
    }

    /// <summary>Preserves an ambiguous result without presenting it as a failed write.</summary>
    /// <param name="snapshot">The project that issued the action.</param>
    /// <param name="nodeName">The node used to send the action.</param>
    /// <param name="verifiedTarget">The captured SSH identity, when available.</param>
    /// <param name="exception">The client error carrying the operation ID.</param>
    /// <param name="action">The localized action label.</param>
    private void ShowUnknownOutcome(ProjectSnapshot? snapshot, string nodeName,
        DaemonOperationTarget? verifiedTarget, DaemonClientException exception, string action)
    {
        if (!ReferenceEquals(snapshot, _snapshot) || !string.Equals(nodeName, SelectedNodeName, StringComparison.Ordinal) ||
            (_operationTracking?.ActiveOperationTarget is { } current && current != verifiedTarget))
        {
            return;
        }

        StopCountdown();
        UnknownOperationId = exception.OperationId ?? string.Empty;
        RefreshTrackedOperations();
        SetError(ConnectionErrors.Describe(exception));
        StatusText = action + "结果待核对。";
    }

    /// <summary>Queries a selected receipt through its original verified SSH identity.</summary>
    /// <returns>The task that queries and updates the operation status.</returns>
    [RelayCommand(CanExecute = nameof(CanQueryTrackedOperation))]
    private async Task QueryTrackedOperationAsync()
    {
        var operation = SelectedTrackedOperation;
        if (_operationTracking is null || operation is null || !CanQueryTrackedOperation())
        {
            return;
        }

        var snapshot = _snapshot;
        IsBusy = true;
        ClearError();
        RefreshCommands();
        try
        {
            var result = await _operationTracking.QueryTrackedOperationAsync(operation, CancellationToken.None);
            if (!IsCurrentTarget(snapshot, operation.Target.NodeName, operation.Target))
            {
                return;
            }

            UnknownOperationId = string.Empty;
            UpdateOperation(result);
            if (result.State == OperationState.AwaitingConfirmation && result.Result?.Pending is { } pending)
            {
                StartCountdown(pending);
            }
            else
            {
                StopCountdown();
            }

            StatusText = "操作状态：" + OperationStateText + "。";
            Notify("推送部署", StatusText);
        }
        catch (Exception exception)
        {
            if (IsCurrentTarget(snapshot, operation.Target.NodeName, operation.Target))
            {
                SetError(ConnectionErrors.Describe(exception));
                StatusText = "暂未核对操作结果。";
            }
        }
        finally
        {
            IsBusy = false;
            RefreshTrackedOperations();
            RefreshCommands();
        }
    }

    /// <summary>Checks that the query still targets the selected operation's verified connection.</summary>
    /// <returns>Whether the operation can be queried.</returns>
    private bool CanQueryTrackedOperation()
    {
        return IsConnected && !IsBusy && SelectedTrackedOperation is { } operation &&
               _operationTracking?.ActiveOperationTarget == operation.Target &&
               string.Equals(operation.Target.NodeName, SelectedNodeName, StringComparison.Ordinal);
    }

    /// <summary>
    /// Handles the selected Node Name Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnSelectedNodeNameChanged(string? value)
    {
        OnPropertyChanged(nameof(HasNode));
        if (_isLoadingProject)
        {
            return;
        }

        ResetForNode();
        UpdateConnectionState();
    }

    /// <summary>
    /// Determines whether pull.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanPull()
    {
        return IsConnected && !IsBusy && HasNode;
    }

    /// <summary>
    /// Determines whether push.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanPush()
    {
        return IsConnected && !IsBusy && HasNode && !HasPendingConfirmation;
    }

    /// <summary>
    /// Determines whether batch Push.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanBatchPush()
    {
        return _multiNode is not null &&
               _multiNode.ConnectedNodeNames.Count > 0 &&
               _snapshot is not null &&
               !IsBusy;
    }

    /// <summary>
    /// Determines whether apply.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanApply()
    {
        return CanPush() && CanMutateActiveNode();
    }

    /// <summary>
    /// Determines whether confirm Or Rollback.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanConfirmOrRollback()
    {
        return IsConnected && !IsBusy && HasPendingConfirmation && CanMutateActiveNode() &&
               (_operationTracking is null || _operationTracking.ActiveOperationTarget == _pendingTarget);
    }

    /// <summary>
    /// Checks the authorized role for the selected active node.
    /// </summary>
    /// <returns>Whether the active connection may change configuration.</returns>
    private bool CanMutateActiveNode()
    {
        return string.Equals(_connection.NodeName, SelectedNodeName, StringComparison.Ordinal) &&
               _connection is IDaemonQueryConnection { ActiveIdentity.Role: TrustRole.Admin };
    }

    /// <summary>
    /// Checks the batch still targets the same local project and SSH connection.
    /// </summary>
    /// <param name="snapshot">The project that started the batch.</param>
    /// <param name="nodeName">The selected target in the batch.</param>
    /// <param name="profile">The profile instance bound to that node's original connection.</param>
    /// <returns>Whether another operation may be issued against the target.</returns>
    private bool IsBatchTargetCurrent(ProjectSnapshot snapshot, string nodeName, ConnectionProfileModel? profile)
    {
        if (ReferenceEquals(snapshot, _snapshot) && profile is not null &&
            ReferenceEquals(profile, _multiNode!.ConnectedProfile(nodeName)))
        {
            return true;
        }

        StatusText = "项目或 SSH 连接已变化，批量推送已停止。";
        return false;
    }

    /// <summary>
    /// Checks that an asynchronously received result still belongs to the selected project node.
    /// </summary>
    /// <param name="snapshot">The original project snapshot.</param>
    /// <param name="nodeName">The original operation target.</param>
    /// <param name="verifiedTarget">The captured SSH identity for a write, if available.</param>
    /// <returns>Whether the result still describes the active target.</returns>
    private bool IsCurrentTarget(ProjectSnapshot? snapshot, string nodeName, DaemonOperationTarget? verifiedTarget = null)
    {
        return ReferenceEquals(snapshot, _snapshot) &&
               string.Equals(nodeName, SelectedNodeName, StringComparison.Ordinal) &&
               string.Equals(nodeName, _connection.NodeName, StringComparison.Ordinal) &&
               (verifiedTarget is null || _operationTracking?.ActiveOperationTarget == verifiedTarget);
    }

    /// <summary>
    /// Refreshes the commands.
    /// </summary>
    private void RefreshCommands()
    {
        PullStateCommand.NotifyCanExecuteChanged();
        ValidateCommand.NotifyCanExecuteChanged();
        PlanCommand.NotifyCanExecuteChanged();
        ApplyCommand.NotifyCanExecuteChanged();
        BatchPushCommand.NotifyCanExecuteChanged();
        ConfirmCommand.NotifyCanExecuteChanged();
        RollbackCommand.NotifyCanExecuteChanged();
        QueryTrackedOperationCommand.NotifyCanExecuteChanged();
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

    /// <summary>Updates the recovery picker when any desktop page records an operation.</summary>
    /// <param name="sender">The connection service that owns the journal.</param>
    /// <param name="e">The event data.</param>
    private void OnTrackedOperationsChanged(object? sender, EventArgs e)
    {
        UiThread.Post(RefreshTrackedOperations);
    }

    /// <summary>Refreshes unresolved receipts for exactly the selected authenticated node.</summary>
    private void RefreshTrackedOperations()
    {
        var records = IsConnected && _operationTracking is not null
            ? _operationTracking.GetTrackedOperations()
            : [];
        var selectedId = SelectedTrackedOperation?.OperationId;
        TrackedOperations.Clear();
        foreach (var record in records)
        {
            TrackedOperations.Add(record);
        }

        SelectedTrackedOperation = TrackedOperations.FirstOrDefault(item => item.OperationId == selectedId) ??
                                   TrackedOperations.FirstOrDefault();
        OnPropertyChanged(nameof(HasTrackedOperations));
        OnPropertyChanged(nameof(HasUnknownOperation));
        QueryTrackedOperationCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Updates the connection State.
    /// </summary>
    private void UpdateConnectionState()
    {
        var verifiedTarget = _operationTracking?.ActiveOperationTarget;
        if (_lastActiveTarget != verifiedTarget)
        {
            _lastActiveTarget = verifiedTarget;
            ResetForNode();
        }

        IsConnected = _connection.IsConnected && string.Equals(_connection.NodeName, SelectedNodeName, StringComparison.Ordinal);
        ConnectionSummary = IsConnected
            ? "已连接 " + (string.IsNullOrWhiteSpace(_connection.NodeName) ? "daemon" : _connection.NodeName)
            : "未连接 daemon";
        if (!IsConnected)
        {
            ResetForNode();
            StatusText = "连接已断开，无法继续推送。";
        }
        else if (!IsRemoteLoaded)
        {
            StatusText = "已连接，请先拉取远端状态，再校验、生成计划并应用。";
        }

        RefreshTrackedOperations();
        RefreshCommands();
    }

    /// <summary>
    /// Resets the for Node.
    /// </summary>
    private void ResetForNode()
    {
        _remoteState = null;
        ConfigurationSyncText = string.Empty;
        UnknownOperationId = string.Empty;
        StopCountdown();
        ClearError();
        IsRemoteLoaded = false;
        GenerationText = "—";
        BaseGenerationText = "0";
        RemoteSummary = "尚未拉取远端状态。";
        RemoteDetail = "拉取状态后可看到当前代次、上次应用与漂移信息。";
        HasPlan = false;
        PlanChanged = false;
        PlanRequiresConfirmation = false;
        PlanSummary = "尚未生成计划。";
        PlanOperations.Clear();
        PlanWarnings = string.Empty;
        HasPlanWarnings = false;
        HasValidation = false;
        ValidationValid = false;
        ValidationSummary = "尚未校验。";
        ValidationMessages.Clear();
        SecretSummary = "未引用密钥。";
        ManifestWarnings = string.Empty;
        HasManifestWarnings = false;
        HasOperationError = false;
        OperationError = string.Empty;
        OperationSummary = "尚未执行操作。";
        OperationStateText = "—";
        OperationProgress = 0;
        UpdateNodeSummary();
        StatusText = IsConnected
            ? "请先拉取远端状态，再校验、生成计划并应用。"
            : "连接已断开，请先在“连接 daemon”页面连接。";
    }

    /// <summary>
    /// Updates the node Summary.
    /// </summary>
    internal void UpdateNodeSummary()
    {
        if (_snapshot is null)
        {
            NodeSummary = "尚未加载项目。";
            IncrementSummary = "尚未加载项目，无法生成推送清单。";
            return;
        }

        if (!HasNode)
        {
            NodeSummary = "请选择要推送的节点。";
            IncrementSummary = "尚未选择节点。";
            return;
        }

        var nodeName = SelectedNodeName!;
        var nodeBlocks = _snapshot.NodeBlocks.TryGetValue(nodeName, out var nodeBlockSet) ? nodeBlockSet : null;
        var nodeConfiguration = _snapshot.Nodes.TryGetValue(nodeName, out var configuration) ? configuration : null;
        var nodeBlockCount = nodeBlocks?.Blocks.Count ?? 0;
        var interfaceCount = nodeConfiguration?.Interfaces.Count ?? 0;
        var tunnelCount = nodeConfiguration?.Tunnels.Count ?? 0;
        NodeSummary = $"节点 {nodeName} · 全局块 {_snapshot.GlobalBlocks.Blocks.Count} · 节点块 {nodeBlockCount} · 资产 {_snapshot.Assets.Count} · 接口 {interfaceCount} · 隧道 {tunnelCount}";

        try
        {
            var preview = ApplyManifestBuilder.Build(_snapshot, nodeName, _remoteState, _secretVault, BuildOptions());
            IncrementSummary = preview.RemoteStateAvailable
                ? $"增量：将上传 {preview.UploadedBlobCount} / {preview.DesiredBlobCount} 个 blob（{FormatBytes(preview.UploadedBytes)}）· BaseGeneration {preview.Manifest.BaseGeneration.ToString(CultureInfo.InvariantCulture)}"
                : $"尚未拉取远端状态：本次将上传全部 {preview.DesiredBlobCount} 个 blob（{FormatBytes(preview.UploadedBytes)}），BaseGeneration 0。";
            UpdateManifestAnnotations(preview);
        }
        catch (Exception exception)
        {
            IncrementSummary = "无法生成推送清单：" + exception.Message;
            SecretSummary = exception is SecretValueMissingException missing
                ? "缺少密钥值：" + string.Join("、", missing.SecretIds)
                : SecretSummary;
        }
    }

    /// <summary>
    /// Updates the remote State.
    /// </summary>
    private void UpdateRemoteState()
    {
        if (_remoteState is null)
        {
            return;
        }

        IsRemoteLoaded = true;
        GenerationText = _remoteState.CurrentGeneration.ToString(CultureInfo.InvariantCulture);
        BaseGenerationText = _remoteState.CurrentGeneration.ToString(CultureInfo.InvariantCulture);
        RemoteSummary = $"代次 {_remoteState.CurrentGeneration.ToString(CultureInfo.InvariantCulture)} · 配置块 {_remoteState.Blocks.Count} · 资产 {_remoteState.Assets.Count} · 漂移 {_remoteState.Drift.Count}";
        var details = new List<string> { "节点 " + _remoteState.NodeName };
        if (!string.IsNullOrWhiteSpace(_remoteState.BirdVersion))
        {
            details.Add("BIRD " + _remoteState.BirdVersion);
        }

        if (_remoteState.LastApply is not null)
        {
            details.Add(
                $"上次应用 {_remoteState.LastApply.AppliedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} by {_remoteState.LastApply.Actor}（{_remoteState.LastApply.Result}）");
        }

        if (_remoteState.Pending is not null)
        {
            details.Add("存在待确认操作");
        }

        RemoteDetail = string.Join(" · ", details);
        UpdateNodeSummary();
    }

    /// <summary>
    /// Refreshes the state Async.
    /// </summary>
    /// <param name="action">The action.</param>
    /// <returns>The task.</returns>
    private async Task RefreshStateAsync(string action)
    {
        if (!TryGetNodeName(out var nodeName))
        {
            return;
        }

        var target = _snapshot;
        try
        {
            var state = await _connection.GetStateAsync(CancellationToken.None);
            if (!IsCurrentTarget(target, nodeName))
            {
                return;
            }

            _remoteState = state;
            UpdateRemoteState();
            StatusText = $"{action}：{nodeName} 当前代次 {state.CurrentGeneration}。";
            Notify("推送部署", StatusText);
        }
        catch (Exception exception)
        {
            StatusText = $"{action}，但刷新状态失败：" + ConnectionErrors.Describe(exception);
            Notify("推送部署", StatusText, NotificationSeverity.Warning);
        }
    }

    /// <summary>
    /// Updates the operation.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    private void UpdateOperation(OperationSnapshot operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        OperationStateText = StateLabel(operation.State);
        OperationProgress = operation.Progress;
        OperationSummary = $"操作 {ShortId(operation.Id)} · {OperationStateText} · {operation.Progress.ToString(CultureInfo.InvariantCulture)}%";
        OperationError = operation.Error ?? string.Empty;
        HasOperationError = !string.IsNullOrWhiteSpace(OperationError);
    }

    /// <summary>
    /// Performs start Countdown.
    /// </summary>
    /// <param name="pending">The pending.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    private void StartCountdown(PendingConfirmation pending)
    {
        ArgumentNullException.ThrowIfNull(pending);
        StopCountdown();

        _pendingOperationId = pending.OperationId;
        _pendingTarget = _operationTracking?.ActiveOperationTarget;
        _pendingDeadline = pending.Deadline;
        HasPendingConfirmation = true;
        PendingSummary = string.IsNullOrWhiteSpace(pending.Summary)
            ? "待确认操作 " + ShortId(pending.OperationId)
            : pending.Summary;
        ApplyCountdown();

        var cancellation = new CancellationTokenSource();
        _countdown = cancellation;
        _ = RunCountdownAsync(cancellation);
        RefreshCommands();
    }

    /// <summary>
    /// Performs run Countdown Async.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <returns>The task.</returns>
    /// <exception cref="OperationCanceledException">Thrown when the operation is canceled.</exception>
    private async Task RunCountdownAsync(CancellationTokenSource source)
    {
        try
        {
            while (!source.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), source.Token);
                if (source.IsCancellationRequested)
                {
                    return;
                }

                UiThread.Post(ApplyCountdown);
                if (DateTimeOffset.UtcNow >= _pendingDeadline)
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (ReferenceEquals(_countdown, source))
            {
                _countdown = null;
                source.Dispose();
            }
        }
    }

    /// <summary>
    /// Performs stop Countdown.
    /// </summary>
    private void StopCountdown()
    {
        var countdown = _countdown;
        _countdown = null;
        if (countdown is not null)
        {
            countdown.Cancel();
            countdown.Dispose();
        }

        _pendingOperationId = null;
        _pendingTarget = null;
        HasPendingConfirmation = false;
        PendingSummary = string.Empty;
        CountdownText = string.Empty;
        RemainingSeconds = 0;
        IsCountdownExpired = false;
        RefreshCommands();
    }

    /// <summary>
    /// Applies the countdown.
    /// </summary>
    private void ApplyCountdown()
    {
        var remaining = _pendingDeadline - DateTimeOffset.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            RemainingSeconds = 0;
            IsCountdownExpired = true;
            CountdownText = "确认窗口已过期：请回滚，或重新推送并确认。";
            return;
        }

        RemainingSeconds = (int)Math.Ceiling(remaining.TotalSeconds);
        IsCountdownExpired = false;
        CountdownText = $"剩余 {RemainingSeconds.ToString(CultureInfo.InvariantCulture)} 秒 · 截止 {_pendingDeadline.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture)}";
    }

    /// <summary>
    /// Attempts to get Node Name.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
    private bool TryGetNodeName(out string nodeName)
    {
        nodeName = SelectedNodeName ?? string.Empty;
        if (_snapshot is null)
        {
            SetError("尚未加载项目，请先在“节点集群”或“配置块”页面导入项目。");
            return false;
        }

        if (string.IsNullOrWhiteSpace(nodeName))
        {
            SetError("请选择要推送的节点。");
            return false;
        }

        return true;
    }

    /// <summary>
    /// Attempts to build Manifest.
    /// </summary>
    /// <param name="build">The optional build.</param>
    /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
    private bool TryBuildManifest(out ManifestBuildResult? build)
    {
        build = null;
        if (!TryGetNodeName(out var nodeName))
        {
            return false;
        }

        try
        {
            build = ApplyManifestBuilder.Build(
                _snapshot!,
                nodeName,
                _remoteState,
                _secretVault,
                BuildOptions());
            UpdateManifestAnnotations(build);
            return true;
        }
        catch (SecretValueMissingException missing)
        {
            SecretSummary = "缺少密钥值：" + string.Join("、", missing.SecretIds);
            SetError("生成推送清单失败：" + missing.Message);
            StatusText = "请先在“网络资源”中分配缺失的 WireGuard 密钥。";
            return false;
        }
        catch (Exception exception)
        {
            SetError("生成推送清单失败：" + exception.Message);
            StatusText = "无法生成推送清单。";
            return false;
        }
    }

    /// <summary>
    /// Builds the options.
    /// </summary>
    /// <returns>The resulting manifest Options.</returns>
    private ManifestOptions BuildOptions()
    {
        var options = new ManifestOptions { AllowDangerous = AllowDangerous };
        if (int.TryParse(CommitConfirmSeconds.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) &&
            seconds > 0)
        {
            options = new ManifestOptions
            {
                AllowDangerous = AllowDangerous,
                CommitConfirmSeconds = Math.Clamp(seconds, 1, 3600)
            };
        }

        return options;
    }

    /// <summary>
    /// Updates the manifest Annotations.
    /// </summary>
    /// <param name="build">The build.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    private void UpdateManifestAnnotations(ManifestBuildResult build)
    {
        ArgumentNullException.ThrowIfNull(build);

        var secrets = build.SecretCount == 0
            ? "未引用密钥。"
            : build.SecretUploadCount == 0
                ? $"密钥 {build.SecretCount} 个（节点上已是同一内容，本次不上传值）。"
                : $"密钥 {build.SecretCount} 个，本次上传 {build.SecretUploadCount} 个值。";
        SecretSummary = secrets;
        ManifestWarnings = build.Warnings.Count == 0
            ? string.Empty
            : string.Join(Environment.NewLine, build.Warnings);
        HasManifestWarnings = build.Warnings.Count > 0;
    }

    /// <summary>
    /// Sets the error.
    /// </summary>
    /// <param name="message">The message.</param>
    private void SetError(string message)
    {
        ErrorText = message;
        Notify("推送部署", message, NotificationSeverity.Error);
        HasError = true;
    }

    /// <summary>
    /// Clears the error.
    /// </summary>
    private void ClearError()
    {
        ErrorText = string.Empty;
        HasError = false;
    }

    /// <summary>
    /// Performs state Label.
    /// </summary>
    /// <param name="state">The state.</param>
    /// <returns>The string.</returns>
    private static string StateLabel(OperationState state)
    {
        return state switch
        {
            OperationState.Queued => "排队中",
            OperationState.Validating => "校验中",
            OperationState.Applying => "应用中",
            OperationState.AwaitingConfirmation => "等待确认",
            OperationState.Succeeded => "成功",
            OperationState.Failed => "失败",
            OperationState.RolledBack => "已回滚",
            OperationState.RollbackFailed => "回滚失败",
            OperationState.RecoveryRequired => "需要恢复",
            _ => state.ToString()
        };
    }

    /// <summary>
    /// Performs short Id.
    /// </summary>
    /// <param name="id">The id.</param>
    /// <returns>The string.</returns>
    private static string ShortId(string id)
    {
        return string.IsNullOrWhiteSpace(id) ? "—" : id.Length <= 10 ? id : id[..10];
    }

    /// <summary>
    /// Performs short Hash.
    /// </summary>
    /// <param name="hash">The hash.</param>
    /// <returns>The string.</returns>
    private static string ShortHash(string hash)
    {
        return string.IsNullOrWhiteSpace(hash) ? "—" : hash.Length <= 12 ? hash : hash[..12];
    }

    /// <summary>
    /// Performs format Bytes.
    /// </summary>
    /// <param name="bytes">The bytes.</param>
    /// <returns>The string.</returns>
    private static string FormatBytes(long bytes)
    {
        if (bytes < 1024)
        {
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        if (bytes < 1024 * 1024)
        {
            return (bytes / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        }

        return (bytes / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
    }
}
