using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class PushViewModel : ObservableObject, IDisposable
    {
        private readonly IDaemonConnection _connection;
        private readonly IMultiNodeConnection? _multiNode;
        private readonly ISecretVault _secretVault;
        private readonly string _incrementExplanation =
            "增量：只上传缺失/变化的 blob。远端已存在的 SHA-256 内容不会重复传输，descriptor 仍然完整下发以描述期望状态。";
        private ProjectSnapshot? _snapshot;
        private StateSnapshot? _remoteState;
        private string? _pendingOperationId;
        private DateTimeOffset _pendingDeadline;
        private CancellationTokenSource? _countdown;
        private bool _isLoadingProject;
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
        private string _nodeSummary = "尚未加载项目。";

        [ObservableProperty]
        private string _incrementSummary = "尚未拉取远端状态：首次推送会上传全部 blob。";

        [ObservableProperty]
        private string _generationText = "—";

        [ObservableProperty]
        private string _baseGenerationText = "0";

        [ObservableProperty]
        private string _remoteSummary = "尚未拉取远端状态。";

        [ObservableProperty]
        private string _remoteDetail = "拉取状态后可看到当前代次、上次应用与漂移信息。";

        [ObservableProperty]
        private bool _isRemoteLoaded;

        [ObservableProperty]
        private string _planSummary = "尚未生成计划。";

        [ObservableProperty]
        private bool _hasPlan;

        [ObservableProperty]
        private bool _planChanged;

        [ObservableProperty]
        private bool _planRequiresConfirmation;

        [ObservableProperty]
        private string _planWarnings = string.Empty;

        [ObservableProperty]
        private bool _hasPlanWarnings;

        [ObservableProperty]
        private string _validationSummary = "尚未校验。";

        [ObservableProperty]
        private bool _hasValidation;

        [ObservableProperty]
        private bool _validationValid;

        [ObservableProperty]
        private string _operationSummary = "尚未执行操作。";

        [ObservableProperty]
        private string _operationStateText = "—";

        [ObservableProperty]
        private int _operationProgress;

        [ObservableProperty]
        private string _operationError = string.Empty;

        [ObservableProperty]
        private bool _hasOperationError;

        [ObservableProperty]
        private bool _hasPendingConfirmation;

        [ObservableProperty]
        private string _pendingSummary = string.Empty;

        [ObservableProperty]
        private string _countdownText = string.Empty;

        [ObservableProperty]
        private int _remainingSeconds;

        [ObservableProperty]
        private bool _isCountdownExpired;

        [ObservableProperty]
        private string _statusText = "先在“连接 daemon”页面建立连接，然后拉取状态。";

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private bool _hasError;

        [ObservableProperty]
        private string _secretSummary = "未引用密钥。";

        [ObservableProperty]
        private string _manifestWarnings = string.Empty;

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

        public PushViewModel(IDaemonConnection connection, ISecretVault secretVault)
        {
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(secretVault);

            _connection = connection;
            _secretVault = secretVault;
            _multiNode = connection as IMultiNodeConnection;
            _connection.ConnectionChanged += OnConnectionChanged;
            UpdateConnectionState();
        }

        public ObservableCollection<string> NodeNames { get; } = [];

        public ObservableCollection<PlanOperationItem> PlanOperations { get; } = [];

        public ObservableCollection<ValidationItem> ValidationMessages { get; } = [];

        public bool HasNode => _snapshot is not null && !string.IsNullOrWhiteSpace(SelectedNodeName);

        public string IncrementExplanation => _incrementExplanation;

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
            OnPropertyChanged(nameof(HasNode));
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _connection.ConnectionChanged -= OnConnectionChanged;
            StopCountdown();
        }

        [RelayCommand(CanExecute = nameof(CanPull))]
        private async Task PullStateAsync()
        {
            if (!TryGetNodeName(out var nodeName))
            {
                return;
            }

            IsBusy = true;
            ClearError();
            StatusText = "正在拉取 " + nodeName + " 的远端状态 ...";
            try
            {
                var state = await _connection.GetStateAsync(CancellationToken.None);
                _remoteState = state;
                UpdateRemoteState();
                if (state.Pending is not null)
                {
                    StartCountdown(state.Pending);
                    StatusText = "已拉取状态：存在待确认操作，请尽快确认或回滚。";
                }
                else
                {
                    StopCountdown();
                    StatusText = $"已拉取 {nodeName} 状态：当前代次 {state.CurrentGeneration}。";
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

        [RelayCommand(CanExecute = nameof(CanPush))]
        private async Task ValidateAsync()
        {
            if (!TryBuildManifest(out var build) || build is null)
            {
                return;
            }

            IsBusy = true;
            ClearError();
            StatusText = "正在校验推送清单 ...";
            try
            {
                var response = await _connection.ValidateAsync(build.Manifest, CancellationToken.None);
                ValidationMessages.Clear();
                foreach (var message in response.Messages)
                {
                    ValidationMessages.Add(new ValidationItem(message));
                }

                HasValidation = true;
                ValidationValid = response.Valid;
                var errors = response.Messages.Count(static message => string.Equals(message.Severity, "Error", StringComparison.OrdinalIgnoreCase));
                var warnings = response.Messages.Count - errors;
                ValidationSummary = response.Valid
                    ? $"校验通过：{errors} 个错误 · {warnings} 个提示 · bird.conf {ShortHash(response.GeneratedBirdConfHash)}"
                    : $"校验未通过：{errors} 个错误 · {warnings} 个提示";
                StatusText = response.Valid ? "校验通过，可以生成计划。" : "校验未通过，请先修正错误。";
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

        [RelayCommand(CanExecute = nameof(CanApply))]
        private async Task ApplyAsync()
        {
            if (!TryBuildManifest(out var build) || build is null)
            {
                return;
            }

            IsBusy = true;
            ClearError();
            StatusText = $"正在应用（base generation {build.Manifest.BaseGeneration.ToString(CultureInfo.InvariantCulture)}）...";
            try
            {
                var operation = await _connection.ApplyAsync(build.Manifest, CancellationToken.None);
                UpdateOperation(operation);
                if (operation.State == OperationState.Failed)
                {
                    StopCountdown();
                    SetError("应用失败：" + (string.IsNullOrWhiteSpace(operation.Error) ? "daemon 未返回错误详情。" : operation.Error));
                    StatusText = "应用失败。";
                }
                else if (operation.Result?.Pending is not null)
                {
                    StartCountdown(operation.Result.Pending);
                    StatusText = "已提交变更，正在等待确认；超时未确认会自动回滚。";
                }
                else if (operation.State == OperationState.AwaitingConfirmation)
                {
                    SetError("daemon 要求二次确认，但没有返回确认信息。请重新拉取状态查看待确认操作。");
                    StatusText = "应用结果不完整。";
                }
                else
                {
                    StopCountdown();
                    await RefreshStateAsync("应用完成");
                }
            }
            catch (Exception exception)
            {
                SetError("应用失败：" + ConnectionErrors.Describe(exception));
                StatusText = "应用失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanBatchPush))]
        private async Task BatchPushAsync()
        {
            if (_snapshot is null || _multiNode is null)
            {
                return;
            }

            var connected = _multiNode.ConnectedNodeNames;
            var targets = _snapshot.Project.Nodes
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
                        StatusText = $"正在批量推送 {node} ...";
                        var state = await _multiNode.GetStateAsync(node, CancellationToken.None);
                        var build = ApplyManifestBuilder.Build(
                            _snapshot,
                            node,
                            state,
                            _secretVault,
                            BuildOptions());
                        var validation = await _multiNode.ValidateAsync(node, build.Manifest, CancellationToken.None);
                        if (!validation.Valid)
                        {
                            hadFailure = true;
                            summary.Add($"{node}: 校验失败");
                            continue;
                        }

                        var plan = await _multiNode.PlanAsync(node, build.Manifest, CancellationToken.None);
                        if (!plan.Changed)
                        {
                            summary.Add($"{node}: 无变更");
                            continue;
                        }

                        var operation = await _multiNode.ApplyAsync(node, build.Manifest, CancellationToken.None);
                        if (operation.State is OperationState.Failed or OperationState.RollbackFailed)
                        {
                            hadFailure = true;
                            summary.Add($"{node}: 失败 ({operation.Error ?? operation.State.ToString()})");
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
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanConfirmOrRollback))]
        private async Task ConfirmAsync()
        {
            if (string.IsNullOrWhiteSpace(_pendingOperationId))
            {
                SetError("当前没有待确认的操作。请重新拉取状态。");
                return;
            }

            var operationId = _pendingOperationId;
            IsBusy = true;
            ClearError();
            StatusText = "正在提交确认 ...";
            try
            {
                var operation = await _connection.ConfirmAsync(operationId, CancellationToken.None);
                UpdateOperation(operation);
                if (operation.State == OperationState.Failed)
                {
                    StopCountdown();
                    SetError("确认失败：" + (string.IsNullOrWhiteSpace(operation.Error) ? "daemon 未返回错误详情。" : operation.Error));
                    StatusText = "确认失败。";
                }
                else if (operation.State == OperationState.AwaitingConfirmation)
                {
                    StatusText = "daemon 仍在等待确认，请稍后重试。";
                }
                else
                {
                    StopCountdown();
                    await RefreshStateAsync("确认完成");
                }
            }
            catch (Exception exception)
            {
                SetError("确认失败：" + ConnectionErrors.Describe(exception));
                StatusText = "确认失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanConfirmOrRollback))]
        private async Task RollbackAsync()
        {
            if (string.IsNullOrWhiteSpace(_pendingOperationId))
            {
                SetError("当前没有可回滚的操作。请重新拉取状态。");
                return;
            }

            var operationId = _pendingOperationId;
            IsBusy = true;
            ClearError();
            StatusText = "正在回滚 ...";
            try
            {
                var operation = await _connection.RollbackAsync(operationId, CancellationToken.None);
                UpdateOperation(operation);
                StopCountdown();
                if (operation.State is OperationState.Failed or OperationState.RollbackFailed)
                {
                    SetError("回滚失败：" + (string.IsNullOrWhiteSpace(operation.Error) ? "请检查节点状态后手动处理。" : operation.Error));
                    StatusText = "回滚失败。";
                }
                else
                {
                    await RefreshStateAsync("回滚完成");
                }
            }
            catch (Exception exception)
            {
                SetError("回滚失败：" + ConnectionErrors.Describe(exception));
                StatusText = "回滚失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        partial void OnSelectedNodeNameChanged(string? value)
        {
            OnPropertyChanged(nameof(HasNode));
            if (_isLoadingProject)
            {
                return;
            }

            ResetForNode();
            RefreshCommands();
        }

        private bool CanPull()
        {
            return IsConnected && !IsBusy && HasNode;
        }

        private bool CanPush()
        {
            return IsConnected && !IsBusy && HasNode && !HasPendingConfirmation;
        }

        private bool CanBatchPush()
        {
            return _multiNode is not null &&
                   _multiNode.ConnectedNodeNames.Count > 0 &&
                   _snapshot is not null &&
                   !IsBusy;
        }

        private bool CanApply()
        {
            return IsConnected && !IsBusy && HasNode && !HasPendingConfirmation;
        }

        private bool CanConfirmOrRollback()
        {
            return IsConnected && !IsBusy && HasPendingConfirmation;
        }

        private void RefreshCommands()
        {
            PullStateCommand.NotifyCanExecuteChanged();
            ValidateCommand.NotifyCanExecuteChanged();
            PlanCommand.NotifyCanExecuteChanged();
            ApplyCommand.NotifyCanExecuteChanged();
            BatchPushCommand.NotifyCanExecuteChanged();
            ConfirmCommand.NotifyCanExecuteChanged();
            RollbackCommand.NotifyCanExecuteChanged();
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
                ResetForNode();
                StatusText = "连接已断开，无法继续推送。";
            }
            else if (!IsRemoteLoaded)
            {
                StatusText = "已连接，请先拉取远端状态，再校验、生成计划并应用。";
            }

            RefreshCommands();
        }

        private void ResetForNode()
        {
            _remoteState = null;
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

        private void UpdateNodeSummary()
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

        private async Task RefreshStateAsync(string action)
        {
            if (!TryGetNodeName(out var nodeName))
            {
                return;
            }

            try
            {
                var state = await _connection.GetStateAsync(CancellationToken.None);
                _remoteState = state;
                UpdateRemoteState();
                StatusText = $"{action}：{nodeName} 当前代次 {state.CurrentGeneration}。";
            }
            catch (Exception exception)
            {
                StatusText = $"{action}，但刷新状态失败：" + ConnectionErrors.Describe(exception);
            }
        }

        private void UpdateOperation(OperationSnapshot operation)
        {
            ArgumentNullException.ThrowIfNull(operation);
            OperationStateText = StateLabel(operation.State);
            OperationProgress = operation.Progress;
            OperationSummary = $"操作 {ShortId(operation.Id)} · {OperationStateText} · {operation.Progress.ToString(CultureInfo.InvariantCulture)}%";
            OperationError = operation.Error ?? string.Empty;
            HasOperationError = !string.IsNullOrWhiteSpace(OperationError);
        }

        private void StartCountdown(PendingConfirmation pending)
        {
            ArgumentNullException.ThrowIfNull(pending);
            StopCountdown();

            _pendingOperationId = pending.OperationId;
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
            HasPendingConfirmation = false;
            PendingSummary = string.Empty;
            CountdownText = string.Empty;
            RemainingSeconds = 0;
            IsCountdownExpired = false;
            RefreshCommands();
        }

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
                StatusText = "请先在“网络资源”页设置缺失的密钥值。";
                return false;
            }
            catch (Exception exception)
            {
                SetError("生成推送清单失败：" + exception.Message);
                StatusText = "无法生成推送清单。";
                return false;
            }
        }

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
                _ => state.ToString()
            };
        }

        private static string ShortId(string id)
        {
            return string.IsNullOrWhiteSpace(id) ? "—" : id.Length <= 10 ? id : id[..10];
        }

        private static string ShortHash(string hash)
        {
            return string.IsNullOrWhiteSpace(hash) ? "—" : hash.Length <= 12 ? hash : hash[..12];
        }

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
}
