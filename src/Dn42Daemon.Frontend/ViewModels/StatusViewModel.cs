using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Runtime observability page. Beyond the BIRD status/protocol snapshot it surfaces the applied
    /// state (generation, drift, reload time), route and raw birdc queries, the daemon-generated
    /// bird.conf (compared with the local preview) and operation lookup.
    /// </summary>
    public sealed partial class StatusViewModel : ObservableObject, IDisposable
    {
        private readonly IConnectionService _connection;
        private readonly IProjectService _project;
        private readonly AppSettings _settings;
        private bool _disposed;

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private string _connectionSummary = "未连接 daemon";

        [ObservableProperty]
        private string _statusText = "连接 daemon 后可查看 BIRD 运行状态、协议、路由与历史。";

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private bool _hasError;

        [ObservableProperty]
        private bool _hasBirdStatus;

        [ObservableProperty]
        private string _birdVersion = "—";

        [ObservableProperty]
        private string _routerId = "—";

        [ObservableProperty]
        private string _serverTime = "—";

        [ObservableProperty]
        private string _lastReconfiguration = "—";

        [ObservableProperty]
        private string _uptime = "—";

        [ObservableProperty]
        private string _birdRaw = string.Empty;

        [ObservableProperty]
        private bool _hasBirdRaw;

        [ObservableProperty]
        private bool _showBirdRaw;

        [ObservableProperty]
        private string _protocolSummary = "尚未拉取协议。";

        [ObservableProperty]
        private string _historySummary = "尚未拉取历史。";

        // Applied state
        [ObservableProperty]
        private bool _hasState;

        [ObservableProperty]
        private string _generationText = "—";

        [ObservableProperty]
        private string _generationIdText = "—";

        [ObservableProperty]
        private string _stateBirdConfHash = "—";

        [ObservableProperty]
        private string _lastBirdReloadText = "—";

        [ObservableProperty]
        private string _lastReconciledText = "—";

        [ObservableProperty]
        private string _lastApplyText = "—";

        [ObservableProperty]
        private string _pendingText = "无待确认操作";

        [ObservableProperty]
        private bool _hasPending;

        [ObservableProperty]
        private string _driftSummary = "尚未拉取漂移信息。";

        [ObservableProperty]
        private bool _hasDrift;

        [ObservableProperty]
        private string _stateErrorText = string.Empty;

        [ObservableProperty]
        private bool _hasStateError;

        // Routes
        [ObservableProperty]
        private string _routeTable = "master4";

        [ObservableProperty]
        private string _routePrefix = string.Empty;

        [ObservableProperty]
        private string _routeLimitText = "200";

        [ObservableProperty]
        private string _routeSummary = "尚未查询路由。";

        [ObservableProperty]
        private bool _hasRoutes;

        [ObservableProperty]
        private bool _routeTruncated;

        [ObservableProperty]
        private string _routeRaw = string.Empty;

        [ObservableProperty]
        private bool _showRouteRaw;

        // Raw birdc
        [ObservableProperty]
        private RawCommandOption _selectedRawCommand = RawCommandOptions.Of(BirdCommandKind.Status);

        [ObservableProperty]
        private string _rawArgument = string.Empty;

        [ObservableProperty]
        private string _rawOutput = string.Empty;

        [ObservableProperty]
        private bool _hasRawOutput;

        [ObservableProperty]
        private string _rawSummary = "选择一个只读命令后执行。";

        // Generated config
        [ObservableProperty]
        private string _configContent = string.Empty;

        [ObservableProperty]
        private bool _hasConfig;

        [ObservableProperty]
        private string _configHash = "—";

        [ObservableProperty]
        private string _localPreviewHash = "—";

        [ObservableProperty]
        private string _configCompareText = "尚未比较。";

        [ObservableProperty]
        private bool _configMatchesLocal;

        [ObservableProperty]
        private bool _configCompareKnown;

        // Operations
        [ObservableProperty]
        private string _operationIdInput = string.Empty;

        [ObservableProperty]
        private string _operationDetail = string.Empty;

        [ObservableProperty]
        private bool _hasOperationDetail;

        public StatusViewModel(
            IConnectionService connection,
            IProjectService project,
            AppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(project);
            ArgumentNullException.ThrowIfNull(settings);

            _connection = connection;
            _project = project;
            _settings = settings;
            _connection.ConnectionChanged += OnConnectionChanged;
            UpdateConnectionState();
        }

        public ObservableCollection<ProtocolRowViewModel> Protocols { get; } = [];

        public ObservableCollection<HistoryRowViewModel> History { get; } = [];

        public ObservableCollection<RouteRowViewModel> Routes { get; } = [];

        public ObservableCollection<DriftRowViewModel> Drift { get; } = [];

        /// <summary>
        /// Raised when the operator clicks the generation of a history row; the shell navigates to the
        /// audit page and preselects that generation.
        /// </summary>
        public event EventHandler<long>? OpenGenerationRequested;

        public IReadOnlyList<RawCommandOption> RawCommands { get; } = RawCommandOptions.All;

        public bool RawArgumentRequired => SelectedRawCommand?.RequiresArgument == true;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _connection.ConnectionChanged -= OnConnectionChanged;
        }

        [RelayCommand(CanExecute = nameof(CanRefresh))]
        private async Task RefreshAsync()
        {
            if (!IsConnected)
            {
                SetError("尚未连接 daemon，请先在“连接 daemon”页面建立连接。");
                return;
            }

            IsBusy = true;
            var errors = new List<string>();
            StatusText = "正在刷新运行状态 ...";
            try
            {
                await RefreshStateAsync();
                await RefreshBirdStatusAsync(errors);
                await RefreshProtocolsAsync(errors);
                await RefreshHistoryAsync(errors);

                if (errors.Count == 0)
                {
                    ClearError();
                    StatusText = $"已刷新运行状态（{DateTime.Now:HH:mm:ss}）。";
                }
                else
                {
                    SetError(string.Join(Environment.NewLine, errors));
                    StatusText = "刷新完成，但部分数据获取失败。";
                }
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanRunQuery))]
        private async Task QueryRoutesAsync()
        {
            var table = RouteTable.Trim();
            if (!PathRules.IsValidBlockId(table))
            {
                SetError("路由表名无效：只允许小写字母、数字、点、下划线或连字符。");
                return;
            }

            var prefix = RoutePrefix.Trim();
            if (prefix.Length > 0 && !NetworkRules.TryParseCidr(prefix, out _))
            {
                SetError("前缀无效：请输入 CIDR，例如 172.20.0.0/16。");
                return;
            }

            var limit = 200;
            if (int.TryParse(RouteLimitText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                limit = Math.Clamp(parsed, 1, 1000);
            }

            IsBusy = true;
            ClearError();
            StatusText = "正在查询路由 ...";
            try
            {
                var response = await _connection.GetBirdRoutesAsync(
                    new BirdRoutesRequest
                    {
                        Table = table,
                        Prefix = prefix.Length == 0 ? null : prefix,
                        Limit = limit
                    },
                    CancellationToken.None);
                Routes.Clear();
                foreach (var row in response.Routes)
                {
                    Routes.Add(new RouteRowViewModel(row));
                }

                HasRoutes = true;
                RouteTruncated = response.Truncated;
                RouteRaw = response.Raw;
                RouteSummary = response.Truncated
                    ? $"返回 {response.Routes.Count} 条（已截断，缩小前缀或降低 limit 可看全）"
                    : $"返回 {response.Routes.Count} 条";
                StatusText = "路由查询完成。";
            }
            catch (Exception exception)
            {
                SetError("查询路由失败：" + ConnectionErrors.Describe(exception));
                StatusText = "查询路由失败，已保留上次结果。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanRunQuery))]
        private async Task RunRawAsync()
        {
            var option = SelectedRawCommand ?? RawCommandOptions.Of(BirdCommandKind.Status);
            var argument = RawArgument.Trim();
            if (option.RequiresArgument && argument.Length == 0)
            {
                SetError("该命令需要参数：" + option.Label);
                return;
            }

            IsBusy = true;
            ClearError();
            StatusText = "正在执行 " + option.Label + " ...";
            try
            {
                var response = await _connection.GetBirdRawAsync(
                    new BirdRawRequest
                    {
                        Command = option.Kind,
                        Argument = argument.Length == 0 ? null : argument
                    },
                    CancellationToken.None);
                RawOutput = response.Raw;
                HasRawOutput = !string.IsNullOrWhiteSpace(response.Raw);
                RawSummary = response.Truncated
                    ? "输出超过 1 MB，已截断；请在节点上直接查看完整输出。"
                    : "命令 " + response.Command + " 执行完成。";
                StatusText = "只读命令执行完成。";
            }
            catch (Exception exception)
            {
                SetError("执行只读命令失败：" + ConnectionErrors.Describe(exception));
                StatusText = "命令执行失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanRunQuery))]
        private async Task LoadConfigAsync()
        {
            IsBusy = true;
            ClearError();
            StatusText = "正在读取节点生成的 bird.conf ...";
            try
            {
                var response = await _connection.GetBirdConfigAsync(CancellationToken.None);
                ConfigContent = response.Content;
                HasConfig = true;
                ConfigHash = string.IsNullOrWhiteSpace(response.Sha256) ? "—" : response.Sha256;
                CompareWithLocalPreview();
                StatusText = "已读取节点生成的 bird.conf。";
            }
            catch (Exception exception)
            {
                SetError("读取生成配置失败：" + ConnectionErrors.Describe(exception));
                StatusText = "读取生成配置失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanLookupOperation))]
        private async Task LookupOperationAsync()
        {
            var id = OperationIdInput.Trim();
            if (id.Length == 0)
            {
                SetError("请输入操作 ID（可在历史行中看到）。");
                return;
            }

            IsBusy = true;
            ClearError();
            StatusText = "正在查询操作 " + ViewModelFormat.ShortId(id) + " ...";
            try
            {
                var operation = await _connection.GetOperationAsync(id, CancellationToken.None);
                OperationDetail = DescribeOperation(operation);
                HasOperationDetail = true;
                StatusText = "操作查询完成。";
            }
            catch (Exception exception)
            {
                SetError("查询操作失败：" + ConnectionErrors.Describe(exception));
                HasOperationDetail = false;
                StatusText = "操作查询失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        partial void OnIsConnectedChanged(bool value)
        {
            RefreshCommands();
        }

        partial void OnIsBusyChanged(bool value)
        {
            RefreshCommands();
        }

        partial void OnSelectedRawCommandChanged(RawCommandOption value)
        {
            OnPropertyChanged(nameof(RawArgumentRequired));
        }

        partial void OnOperationIdInputChanged(string value)
        {
            RefreshCommands();
        }

        private bool CanRefresh()
        {
            return IsConnected && !IsBusy;
        }

        private bool CanRunQuery()
        {
            return IsConnected && !IsBusy;
        }

        private bool CanLookupOperation()
        {
            return IsConnected && !IsBusy && !string.IsNullOrWhiteSpace(OperationIdInput);
        }

        private void RefreshCommands()
        {
            RefreshCommand.NotifyCanExecuteChanged();
            QueryRoutesCommand.NotifyCanExecuteChanged();
            RunRawCommand.NotifyCanExecuteChanged();
            LoadConfigCommand.NotifyCanExecuteChanged();
            LookupOperationCommand.NotifyCanExecuteChanged();
        }

        private async Task RefreshStateAsync()
        {
            try
            {
                var state = await _connection.GetStateAsync(CancellationToken.None);
                GenerationText = state.CurrentGeneration.ToString(CultureInfo.InvariantCulture);
                GenerationIdText = string.IsNullOrWhiteSpace(state.CurrentGenerationId)
                    ? "—"
                    : ViewModelFormat.ShortHash(state.CurrentGenerationId, 16);
                StateBirdConfHash = ViewModelFormat.ShortHash(state.GeneratedBirdConfHash);
                LastBirdReloadText = ViewModelFormat.TimeOrDash(state.LastBirdReloadAt);
                LastReconciledText = ViewModelFormat.TimeOrDash(state.LastReconciledAt);
                LastApplyText = state.LastApply is null
                    ? "—"
                    : $"{ViewModelFormat.Time(state.LastApply.AppliedAt)} · {state.LastApply.Actor} · {state.LastApply.Result}";
                HasPending = state.Pending is not null;
                PendingText = state.Pending is null
                    ? "无待确认操作"
                    : $"待确认 {ViewModelFormat.ShortId(state.Pending.OperationId)} · 截止 {ViewModelFormat.Time(state.Pending.Deadline, "HH:mm:ss")}";
                Drift.Clear();
                foreach (var item in state.Drift)
                {
                    Drift.Add(new DriftRowViewModel(item));
                }

                HasDrift = Drift.Count > 0;
                DriftSummary = HasDrift ? $"{Drift.Count} 项漂移" : "没有检测到漂移。";
                HasState = true;
                StateErrorText = string.Empty;
                HasStateError = false;
            }
            catch (Exception exception)
            {
                // The applied state is supplementary here; BIRD status/protocols are the primary
                // signals, so a state failure is surfaced in its own tab instead of the page banner.
                StateErrorText = "读取节点状态失败：" + ConnectionErrors.Describe(exception);
                HasStateError = true;
                DriftSummary = "尚未拉取漂移信息。";
            }
        }

        private void CompareWithLocalPreview()
        {
            ConfigCompareKnown = false;
            ConfigMatchesLocal = false;
            var snapshot = _project.Snapshot;
            var nodeName = _connection.NodeName;
            if (snapshot is null || string.IsNullOrWhiteSpace(nodeName))
            {
                ConfigCompareText = "未加载项目，无法比较本地预览。";
                return;
            }

            if (!snapshot.Nodes.ContainsKey(nodeName))
            {
                ConfigCompareText = $"项目中不存在节点“{nodeName}”，无法比较本地预览。";
                return;
            }

            try
            {
                var preview = BirdPreviewBuilder.Build(new BirdPreviewRequest
                {
                    Snapshot = snapshot,
                    NodeName = nodeName,
                    BirdRoot = string.IsNullOrWhiteSpace(_settings.BirdRoot) ? AppSettings.DefaultBirdRoot : _settings.BirdRoot
                });
                LocalPreviewHash = string.IsNullOrWhiteSpace(preview.BirdConfHash) ? "—" : preview.BirdConfHash;
                if (!preview.Success)
                {
                    ConfigCompareText = "本地预览生成失败：" + preview.ErrorMessage;
                    return;
                }

                ConfigCompareKnown = true;
                ConfigMatchesLocal = string.Equals(preview.BirdConfHash, ConfigHash, StringComparison.Ordinal);
                ConfigCompareText = ConfigMatchesLocal
                    ? "本地预览与节点生成结果一致。"
                    : "本地预览与节点生成结果不一致：节点的 blocks/assets 或 birdRoot 可能与项目不同（例如有人直接推送或手工改动过）。";
            }
            catch (Exception exception)
            {
                ConfigCompareText = "本地预览计算失败：" + exception.Message;
            }
        }

        private async Task RefreshBirdStatusAsync(List<string> errors)
        {
            try
            {
                var status = await _connection.GetBirdStatusAsync(CancellationToken.None);
                BirdVersion = ValueOrDash(status.Version);
                RouterId = ValueOrDash(status.RouterId);
                ServerTime = ValueOrDash(status.ServerTime);
                LastReconfiguration = ValueOrDash(status.LastReconfiguration);
                Uptime = ValueOrDash(status.Uptime);
                BirdRaw = status.Raw;
                HasBirdRaw = !string.IsNullOrWhiteSpace(status.Raw);
                HasBirdStatus = true;
            }
            catch (Exception exception)
            {
                errors.Add("BIRD 状态：" + ConnectionErrors.Describe(exception));
            }
        }

        private async Task RefreshProtocolsAsync(List<string> errors)
        {
            try
            {
                var protocols = await _connection.GetBirdProtocolsAsync(
                    includeAll: false,
                    protocolName: null,
                    CancellationToken.None);
                Protocols.Clear();
                foreach (var protocol in protocols)
                {
                    Protocols.Add(new ProtocolRowViewModel(protocol));
                }

                ProtocolSummary = protocols.Count == 0
                    ? "BIRD 未返回协议。"
                    : $"{protocols.Count} 个协议 · 其中 {protocols.Count(static protocol => string.Equals(protocol.State, "up", StringComparison.OrdinalIgnoreCase))} 个 up";
            }
            catch (Exception exception)
            {
                errors.Add("协议列表：" + ConnectionErrors.Describe(exception));
            }
        }

        private async Task RefreshHistoryAsync(List<string> errors)
        {
            try
            {
                var history = await _connection.GetHistoryAsync(limit: 20, CancellationToken.None);
                History.Clear();
                foreach (var entry in history)
                {
                    History.Add(new HistoryRowViewModel(entry, OnOpenGeneration));
                }

                HistorySummary = history.Count == 0
                    ? "暂无操作历史。"
                    : $"最近 {history.Count} 条操作记录";
            }
            catch (Exception exception)
            {
                errors.Add("操作历史：" + ConnectionErrors.Describe(exception));
            }
        }

        private void OnOpenGeneration(long generation)
        {
            if (generation > 0)
            {
                OpenGenerationRequested?.Invoke(this, generation);
            }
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
                StatusText = "连接已断开，无法刷新运行状态。";
                HasState = false;
            }

            RefreshCommands();
        }

        private static string DescribeOperation(OperationSnapshot operation)
        {
            var lines = new List<string>
            {
                "操作 ID：     " + operation.Id,
                "状态：        " + StateLabel(operation.State),
                "进度：        " + operation.Progress.ToString(CultureInfo.InvariantCulture) + "%",
                "开始时间：    " + ViewModelFormat.Time(operation.StartedAt),
                "完成时间：    " + ViewModelFormat.TimeOrDash(operation.CompletedAt)
            };

            if (!string.IsNullOrWhiteSpace(operation.Error))
            {
                lines.Add("错误：        " + operation.Error);
            }

            if (operation.Result is { } result)
            {
                lines.Add("发生变更：    " + (result.Changed ? "是" : "否"));
                if (result.State is { } state)
                {
                    lines.Add("代次：        " + state.CurrentGeneration.ToString(CultureInfo.InvariantCulture));
                    lines.Add("bird.conf：   " + ViewModelFormat.ShortHash(state.GeneratedBirdConfHash));
                }

                if (result.Pending is { } pending)
                {
                    lines.Add("待确认截止：  " + ViewModelFormat.Time(pending.Deadline));
                }
            }

            return string.Join(Environment.NewLine, lines);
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

        private static string ValueOrDash(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value;
        }
    }
}
