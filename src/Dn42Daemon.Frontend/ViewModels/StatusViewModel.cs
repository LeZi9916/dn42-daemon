using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Sockets;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// Runtime observability page. Beyond the BIRD status/protocol snapshot it surfaces the applied
/// state (generation, drift, reload time), route and raw birdc queries, the daemon-generated
/// bird.conf (compared with the local preview) and operation lookup.
/// </summary>
public sealed partial class StatusViewModel : WorkspaceViewModel, IDisposable
{
    /// <summary>
    /// Backing field that stores the connection.
    /// </summary>
    private readonly IConnectionService _connection;
    /// <summary>
    /// Backing field that stores the project.
    /// </summary>
    private readonly IProjectService _project;
    /// <summary>
    /// Backing field that stores the settings.
    /// </summary>
    private readonly AppSettings _settings;
    /// <summary>
    /// Backing field that stores the disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>Verified connection that owns the BIRD data displayed on the page.</summary>
    private DaemonInfoResponse? _birdIdentity;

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
    /// Backing field for the status Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _statusText = "连接 daemon 后可查看 BIRD 运行状态、协议、路由与历史。";

    /// <summary>
    /// Backing field for the error Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _errorText = string.Empty;

    /// <summary>Input validation feedback for the route query form.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRoutesInputError))]
    private string _routesInputError = string.Empty;

    /// <summary>Gets whether the route query form should show an input error.</summary>
    public bool HasRoutesInputError => RoutesInputError.Length > 0;

    /// <summary>Input validation feedback for the raw command form.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRawCommandInputError))]
    private string _rawCommandInputError = string.Empty;

    /// <summary>Gets whether the raw command form should show an input error.</summary>
    public bool HasRawCommandInputError => RawCommandInputError.Length > 0;

    /// <summary>Input validation feedback for the operation lookup form.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOperationInputError))]
    private string _operationInputError = string.Empty;

    /// <summary>Gets whether the operation lookup form should show an input error.</summary>
    public bool HasOperationInputError => OperationInputError.Length > 0;

    /// <summary>
    /// Backing field for the has Error observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasError;

    /// <summary>
    /// Backing field for the has Bird Status observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasBirdStatus;

    /// <summary>Freshness of the displayed BIRD status.</summary>
    [ObservableProperty]
    private BirdSnapshotViewModel _birdSnapshot = BirdSnapshotViewModel.Empty;

    /// <summary>Freshness of the displayed protocol and BGP neighbor rows.</summary>
    [ObservableProperty]
    private BirdSnapshotViewModel _protocolSnapshot = BirdSnapshotViewModel.Empty;

    /// <summary>
    /// Backing field for the bird Version observable property.
    /// </summary>
    [ObservableProperty]
    private string _birdVersion = "—";

    /// <summary>
    /// Backing field for the router Id observable property.
    /// </summary>
    [ObservableProperty]
    private string _routerId = "—";

    /// <summary>
    /// Backing field for the server Time observable property.
    /// </summary>
    [ObservableProperty]
    private string _serverTime = "—";

    /// <summary>
    /// Backing field for the last Reconfiguration observable property.
    /// </summary>
    [ObservableProperty]
    private string _lastReconfiguration = "—";

    /// <summary>
    /// Backing field for the uptime observable property.
    /// </summary>
    [ObservableProperty]
    private string _uptime = "—";

    /// <summary>
    /// Backing field for the bird Raw observable property.
    /// </summary>
    [ObservableProperty]
    private string _birdRaw = string.Empty;

    /// <summary>
    /// Backing field for the has Bird Raw observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasBirdRaw;

    /// <summary>
    /// Backing field for the show Bird Raw observable property.
    /// </summary>
    [ObservableProperty]
    private bool _showBirdRaw;

    /// <summary>
    /// Backing field for the protocol Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _protocolSummary = "尚未拉取协议。";

    /// <summary>
    /// Backing field for the history Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _historySummary = "尚未拉取历史。";

    // Applied state
    /// <summary>
    /// Backing field for the has State observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasState;

    /// <summary>
    /// Backing field for the generation Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _generationText = "—";

    /// <summary>
    /// Backing field for the generation Id Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _generationIdText = "—";

    /// <summary>
    /// Backing field for the state Bird Conf Hash observable property.
    /// </summary>
    [ObservableProperty]
    private string _stateBirdConfHash = "—";

    /// <summary>
    /// Backing field for the last Bird Reload Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _lastBirdReloadText = "—";

    /// <summary>
    /// Backing field for the last Reconciled Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _lastReconciledText = "—";

    /// <summary>
    /// Backing field for the last Apply Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _lastApplyText = "—";

    /// <summary>
    /// Backing field for the pending Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _pendingText = "无待确认操作";

    /// <summary>
    /// Backing field for the has Pending observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasPending;

    /// <summary>
    /// Backing field for the drift Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _driftSummary = "尚未拉取漂移信息。";

    /// <summary>
    /// Backing field for the has Drift observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasDrift;

    /// <summary>
    /// Backing field for the state Error Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _stateErrorText = string.Empty;

    /// <summary>
    /// Backing field for the has State Error observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasStateError;

    // Routes
    /// <summary>
    /// Backing field for the route Table observable property.
    /// </summary>
    [ObservableProperty]
    private string _routeTable = string.Empty;

    /// <summary>
    /// Backing field for the route Prefix observable property.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DefaultRouteTable))]
    private string _routePrefix = string.Empty;

    /// <summary>
    /// Backing field for the route Limit Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _routeLimitText = "200";

    /// <summary>
    /// Backing field for the route Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _routeSummary = "尚未查询路由。";

    /// <summary>
    /// Backing field for the has Routes observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasRoutes;

    /// <summary>
    /// Backing field for the route Truncated observable property.
    /// </summary>
    [ObservableProperty]
    private bool _routeTruncated;

    /// <summary>
    /// Backing field for the route Raw observable property.
    /// </summary>
    [ObservableProperty]
    private string _routeRaw = string.Empty;

    /// <summary>
    /// Backing field for the show Route Raw observable property.
    /// </summary>
    [ObservableProperty]
    private bool _showRouteRaw;

    // Raw birdc
    /// <summary>
    /// Backing field for the selected Raw Command observable property.
    /// </summary>
    [ObservableProperty]
    private RawCommandOption _selectedRawCommand = RawCommandOptions.Of(BirdCommandKind.Status);

    /// <summary>
    /// Backing field for the raw Argument observable property.
    /// </summary>
    [ObservableProperty]
    private string _rawArgument = string.Empty;

    /// <summary>
    /// Backing field for the raw Output observable property.
    /// </summary>
    [ObservableProperty]
    private string _rawOutput = string.Empty;

    /// <summary>
    /// Backing field for the has Raw Output observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasRawOutput;

    /// <summary>
    /// Backing field for the raw Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _rawSummary = "选择一个只读命令后执行。";

    // Generated config
    /// <summary>
    /// Backing field for the config Content observable property.
    /// </summary>
    [ObservableProperty]
    private string _configContent = string.Empty;

    /// <summary>
    /// Backing field for the has Config observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasConfig;

    /// <summary>
    /// Backing field for the config Hash observable property.
    /// </summary>
    [ObservableProperty]
    private string _configHash = "—";

    /// <summary>
    /// Backing field for the local Preview Hash observable property.
    /// </summary>
    [ObservableProperty]
    private string _localPreviewHash = "—";

    /// <summary>
    /// Backing field for the config Compare Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _configCompareText = "尚未比较。";

    /// <summary>
    /// Backing field for the config Matches Local observable property.
    /// </summary>
    [ObservableProperty]
    private bool _configMatchesLocal;

    /// <summary>
    /// Backing field for the config Compare Known observable property.
    /// </summary>
    [ObservableProperty]
    private bool _configCompareKnown;

    // Operations
    /// <summary>
    /// Backing field for the operation Id Input observable property.
    /// </summary>
    [ObservableProperty]
    private string _operationIdInput = string.Empty;

    /// <summary>
    /// Backing field for the operation Detail observable property.
    /// </summary>
    [ObservableProperty]
    private string _operationDetail = string.Empty;

    /// <summary>
    /// Backing field for the has Operation Detail observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasOperationDetail;

    /// <summary>
    /// Initializes a new instance of the StatusViewModel class.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="project">The project to use.</param>
    /// <param name="settings">The settings.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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

    /// <summary>
    /// Gets or sets the protocols.
    /// </summary>
    public ObservableCollection<ProtocolRowViewModel> Protocols { get; } = [];

    /// <summary>
    /// Gets or sets the history.
    /// </summary>
    public ObservableCollection<HistoryRowViewModel> History { get; } = [];

    /// <summary>
    /// Gets or sets the routes.
    /// </summary>
    public ObservableCollection<RouteRowViewModel> Routes { get; } = [];

    /// <summary>Gets the built-in table used when the operator leaves the table blank.</summary>
    public string DefaultRouteTable =>
        NetworkRules.TryParseCidr(RoutePrefix?.Trim(), out var network) &&
        network.BaseAddress.AddressFamily == AddressFamily.InterNetworkV6 ? "master6" : "master4";

    /// <summary>
    /// Gets or sets the drift.
    /// </summary>
    public ObservableCollection<DriftRowViewModel> Drift { get; } = [];

    /// <summary>
    /// Raised when the operator clicks the generation of a history row; the shell navigates to the
    /// audit page and preselects that generation.
    /// </summary>
    public event EventHandler<long>? OpenGenerationRequested;

    /// <summary>
    /// Gets or sets the raw Commands.
    /// </summary>
    public IReadOnlyList<RawCommandOption> RawCommands { get; } = RawCommandOptions.All;

    /// <summary>
    /// Gets or sets a value indicating whether raw Argument Required.
    /// </summary>
    public bool RawArgumentRequired => SelectedRawCommand?.RequiresArgument == true;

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
    }

    /// <summary>
    /// Refreshes the async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private Task RefreshAsync()
    {
        if (!IsConnected)
        {
            SetError("尚未连接 daemon，请先在“连接 daemon”页面建立连接。");
            return Task.CompletedTask;
        }

        return RefreshStatusAsync(null, automatic: false, CancellationToken.None);
    }

    /// <summary>Refreshes runtime telemetry, with an optional shared applied-state read.</summary>
    /// <param name="state">The applied state, if the shared read succeeded.</param>
    /// <param name="automatic">Whether this is a background refresh.</param>
    /// <param name="cancellationToken">Cancels work for an abandoned selection.</param>
    /// <returns>A task that completes when the refresh is finished.</returns>
    internal async Task RefreshStatusAsync(StateSnapshot? state, bool automatic, CancellationToken cancellationToken)
    {
        if (!CanRefresh() || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        IsBusy = true;
        var errors = new List<string>();
        var identity = _connection.ActiveIdentity;
        StatusText = "正在刷新运行状态 ...";
        try
        {
            if (!automatic)
            {
                await RefreshStateAsync(identity, cancellationToken);
            }
            else if (state is not null)
            {
                ApplyState(state);
            }

            await RefreshBirdStatusAsync(errors, identity, cancellationToken);
            await RefreshProtocolsAsync(errors, identity, cancellationToken);
            await RefreshHistoryAsync(errors, identity, cancellationToken);
            if (!IsCurrentRefresh(identity, cancellationToken))
            {
                return;
            }

            if (errors.Count == 0)
            {
                ClearError();
                StatusText = $"已刷新运行状态（{DateTime.Now:HH:mm:ss}）。";
                if (!automatic)
                {
                    Notify("运行状态", "已刷新运行状态。");
                }
            }
            else
            {
                SetError(string.Join(Environment.NewLine, errors), notify: !automatic);
                StatusText = "刷新完成，但部分数据获取失败。";
            }
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }
    }

    /// <summary>
    /// Performs query Routes Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanRunQuery))]
    private async Task QueryRoutesAsync()
    {
        var prefix = RoutePrefix?.Trim() ?? string.Empty;
        var hasPrefix = NetworkRules.TryParseCidr(prefix, out var network);
        if (prefix.Length > 0 && !hasPrefix)
        {
            RoutesInputError = SetInputError("前缀无效。请输入 IPv4 或 IPv6 CIDR，例如 172.20.0.0/16 或 fd00::/48。");
            return;
        }

        var defaultTable = hasPrefix && network.BaseAddress.AddressFamily == AddressFamily.InterNetworkV6 ? "master6" : "master4";
        var table = string.IsNullOrWhiteSpace(RouteTable) ? defaultTable : RouteTable.Trim();
        if (!PathRules.IsValidBlockId(table) || table.Any(char.IsControl))
        {
            RoutesInputError = SetInputError("路由表名无效。请输入由小写字母、数字、点、下划线或连字符组成的表名。");
            return;
        }

        if (hasPrefix && table is ("master4" or "master6") && table != defaultTable)
        {
            RoutesInputError = SetInputError($"前缀与 {table} 的地址族不匹配。请选择 {defaultTable} 或清空路由表以自动选择。");
            return;
        }

        var limit = 200;
        if (int.TryParse(RouteLimitText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            limit = Math.Clamp(parsed, 1, 1000);
        }

        IsBusy = true;
        ClearError();
        var identity = _connection.ActiveIdentity;
        StatusText = "正在查询路由 ...";
        try
        {
            var response = await _connection.GetBirdRoutesAsync(
                new BirdRoutesRequest
                {
                    Table = table,
                    Prefix = hasPrefix ? prefix : null,
                    Limit = limit
                },
                CancellationToken.None);
            if (!IsCurrentBirdConnection(identity))
            {
                return;
            }

            Routes.Clear();
            foreach (var row in response.Routes)
            {
                Routes.Add(new RouteRowViewModel(row));
            }

            HasRoutes = true;
            RouteTruncated = response.Truncated;
            RouteRaw = response.Raw;
            var query = hasPrefix ? $"{table} · {prefix}" : table;
            RouteSummary = response.Truncated
                ? $"{query} · 返回 {response.Routes.Count} 条（已截断）"
                : $"{query} · 返回 {response.Routes.Count} 条";
            StatusText = "路由查询完成。";
            Notify("运行状态", StatusText);
        }
        catch (Exception exception)
        {
            if (IsCurrentBirdConnection(identity))
            {
                SetError("查询路由失败：" + ConnectionErrors.Describe(exception));
                StatusText = "查询路由失败，已保留上次结果。";
            }
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }
    }

    /// <summary>
    /// Performs run Raw Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanRunQuery))]
    private async Task RunRawAsync()
    {
        var option = SelectedRawCommand ?? RawCommandOptions.Of(BirdCommandKind.Status);
        var argument = RawArgument.Trim();
        if (option.RequiresArgument && argument.Length == 0)
        {
            RawCommandInputError = SetInputError("该命令需要参数：" + option.Label);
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
            Notify("运行状态", StatusText);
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

    /// <summary>
    /// Loads the config Async.
    /// </summary>
    /// <returns>The task.</returns>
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
            Notify("运行状态", StatusText);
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

    /// <summary>
    /// Performs lookup Operation Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanLookupOperation))]
    private async Task LookupOperationAsync()
    {
        var id = OperationIdInput.Trim();
        if (id.Length == 0)
        {
            OperationInputError = SetInputError("请输入操作 ID（可在历史行中看到）。");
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
            Notify("运行状态", StatusText);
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

    /// <summary>
    /// Handles the is Connected Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnIsConnectedChanged(bool value)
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
    /// Handles the selected Raw Command Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnSelectedRawCommandChanged(RawCommandOption value)
    {
        OnPropertyChanged(nameof(RawArgumentRequired));
    }

    /// <summary>
    /// Handles the operation Id Input Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnOperationIdInputChanged(string value)
    {
        RefreshCommands();
    }

    /// <summary>
    /// Determines whether refresh.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanRefresh()
    {
        return IsConnected && !IsBusy;
    }

    /// <summary>
    /// Determines whether run Query.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanRunQuery()
    {
        return IsConnected && !IsBusy;
    }

    /// <summary>
    /// Determines whether lookup Operation.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanLookupOperation()
    {
        return IsConnected && !IsBusy && !string.IsNullOrWhiteSpace(OperationIdInput);
    }

    /// <summary>
    /// Refreshes the commands.
    /// </summary>
    private void RefreshCommands()
    {
        RefreshCommand.NotifyCanExecuteChanged();
        QueryRoutesCommand.NotifyCanExecuteChanged();
        RunRawCommand.NotifyCanExecuteChanged();
        LoadConfigCommand.NotifyCanExecuteChanged();
        LookupOperationCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Reads and displays the applied state for a manual refresh.</summary>
    /// <param name="identity">The connection at the start of the refresh.</param>
    /// <param name="cancellationToken">Cancels work for an abandoned selection.</param>
    /// <returns>A task that completes when the state read finishes.</returns>
    private async Task RefreshStateAsync(DaemonInfoResponse? identity, CancellationToken cancellationToken)
    {
        try
        {
            var state = await _connection.GetStateAsync(cancellationToken);
            if (IsCurrentRefresh(identity, cancellationToken))
            {
                ApplyState(state);
            }
        }
        catch (Exception exception)
        {
            if (IsCurrentRefresh(identity, cancellationToken))
            {
                StateErrorText = "读取节点状态失败：" + ConnectionErrors.Describe(exception);
                HasStateError = true;
            }
        }
    }

    /// <summary>Displays the applied generation, pending confirmation and drift.</summary>
    /// <param name="state">The applied state for the current node.</param>
    private void ApplyState(StateSnapshot state)
    {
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

    /// <summary>
    /// Performs compare With Local Preview.
    /// </summary>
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
                Standalone = true,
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
                : "本地预览与节点生成结果不一致。请核对已应用代次和节点本机的配置输入。";
        }
        catch (Exception exception)
        {
            ConfigCompareText = "本地预览计算失败：" + exception.Message;
        }
    }

    /// <summary>Refreshes the router status and its snapshot metadata.</summary>
    /// <param name="errors">Refresh errors displayed on the page.</param>
    /// <param name="identity">Verified connection active when the refresh began.</param>
    /// <param name="cancellationToken">Cancels work for an abandoned selection.</param>
    /// <returns>A task that completes when this part of the refresh finishes.</returns>
    private async Task RefreshBirdStatusAsync(List<string> errors, DaemonInfoResponse? identity, CancellationToken cancellationToken)
    {
        if (!IsCurrentRefresh(identity, cancellationToken))
        {
            return;
        }

        try
        {
            var response = await _connection.GetBirdStatusAsync(cancellationToken);
            if (!IsCurrentRefresh(identity, cancellationToken))
            {
                return;
            }

            var status = response.Status;
            BirdVersion = ValueOrDash(status.Version);
            RouterId = ValueOrDash(status.RouterId);
            ServerTime = ValueOrDash(status.ServerTime);
            LastReconfiguration = ValueOrDash(status.LastReconfiguration);
            Uptime = ValueOrDash(status.Uptime);
            BirdRaw = status.Raw;
            HasBirdRaw = !string.IsNullOrWhiteSpace(status.Raw);
            BirdSnapshot = BirdSnapshotViewModel.FromResponse(response.SampledAt, response.Stale);
            HasBirdStatus = true;
        }
        catch (Exception exception)
        {
            if (IsCurrentRefresh(identity, cancellationToken))
            {
                BirdSnapshot = MarkSnapshotReadFailure(BirdSnapshot, exception);
                errors.Add("BIRD 状态：" + ConnectionErrors.Describe(exception));
            }
        }
    }

    /// <summary>Refreshes protocols with structured BGP details and snapshot metadata.</summary>
    /// <param name="errors">Refresh errors displayed on the page.</param>
    /// <param name="identity">Verified connection active when the refresh began.</param>
    /// <param name="cancellationToken">Cancels work for an abandoned selection.</param>
    /// <returns>A task that completes when this part of the refresh finishes.</returns>
    private async Task RefreshProtocolsAsync(List<string> errors, DaemonInfoResponse? identity, CancellationToken cancellationToken)
    {
        if (!IsCurrentRefresh(identity, cancellationToken))
        {
            return;
        }

        try
        {
            var response = await _connection.GetBirdProtocolsAsync(
                includeAll: true,
                protocolName: null,
                cancellationToken);
            if (!IsCurrentRefresh(identity, cancellationToken))
            {
                return;
            }

            var protocols = response.Protocols;
            Protocols.Clear();
            foreach (var protocol in protocols)
            {
                Protocols.Add(new ProtocolRowViewModel(protocol));
            }

            ProtocolSnapshot = BirdSnapshotViewModel.FromResponse(response.SampledAt, response.Stale);
            ProtocolSummary = protocols.Count == 0
                ? "BIRD 未返回协议。"
                : $"{protocols.Count} 个协议 · 其中 {protocols.Count(static protocol => string.Equals(protocol.State, "up", StringComparison.OrdinalIgnoreCase))} 个 up";
        }
        catch (Exception exception)
        {
            if (IsCurrentRefresh(identity, cancellationToken))
            {
                ProtocolSnapshot = MarkSnapshotReadFailure(ProtocolSnapshot, exception);
                errors.Add("协议列表：" + ConnectionErrors.Describe(exception));
            }
        }
    }

    /// <summary>
    /// Refreshes the history Async.
    /// </summary>
    /// <param name="errors">The errors.</param>
    /// <returns>The task.</returns>
    /// <param name="identity">The connection at the start of the refresh.</param>
    /// <param name="cancellationToken">Cancels work for an abandoned selection.</param>
    private async Task RefreshHistoryAsync(List<string> errors, DaemonInfoResponse? identity, CancellationToken cancellationToken)
    {
        if (!IsCurrentRefresh(identity, cancellationToken))
        {
            return;
        }

        try
        {
            var history = await _connection.GetHistoryAsync(limit: 20, cancellationToken);
            if (!IsCurrentRefresh(identity, cancellationToken))
            {
                return;
            }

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
            if (IsCurrentRefresh(identity, cancellationToken))
            {
                errors.Add("操作历史：" + ConnectionErrors.Describe(exception));
            }
        }
    }

    /// <summary>
    /// Handles the open Generation event or notification.
    /// </summary>
    /// <param name="generation">The generation.</param>
    private void OnOpenGeneration(long generation)
    {
        if (generation > 0)
        {
            OpenGenerationRequested?.Invoke(this, generation);
        }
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
        var identity = _connection.ActiveIdentity;
        if (!ReferenceEquals(_birdIdentity, identity))
        {
            _birdIdentity = identity;
            ClearBirdData();
            History.Clear();
            HistorySummary = "尚未拉取操作历史。";
            HasState = false;
            HasStateError = false;
            ClearError();
            StatusText = "请刷新以查看当前节点的运行状态。";
        }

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

    /// <summary>Checks whether a refresh can still publish telemetry.</summary>
    /// <param name="identity">The connection at the start of the refresh.</param>
    /// <param name="cancellationToken">Cancels work for an abandoned selection.</param>
    /// <returns>Whether the page still represents the same active connection.</returns>
    private bool IsCurrentRefresh(DaemonInfoResponse? identity, CancellationToken cancellationToken)
    {
        return !_disposed && !cancellationToken.IsCancellationRequested && IsCurrentBirdConnection(identity);
    }

    /// <summary>Checks whether a BIRD request still belongs to the active verified connection.</summary>
    /// <param name="identity">Connection identity captured by the request.</param>
    /// <returns>Whether the request can still update this node's display.</returns>
    private bool IsCurrentBirdConnection(DaemonInfoResponse? identity)
    {
        return IsConnected && ReferenceEquals(identity, _connection.ActiveIdentity);
    }

    /// <summary>Marks previously displayed data as unconfirmed after a failed read.</summary>
    /// <param name="snapshot">The previously displayed snapshot data.</param>
    /// <param name="failure">The error encountered while reading the snapshot.</param>
    /// <returns>The previous collection time with the current read failure status.</returns>
    private static BirdSnapshotViewModel MarkSnapshotReadFailure(BirdSnapshotViewModel snapshot, Exception failure)
    {
        return snapshot with
        {
            FreshnessText = failure is DaemonClientException { Code: "bird_unavailable" }
                ? "快照不可用（可能已过期）"
                : "刷新失败 · 新鲜度未知",
            ShowWarning = true
        };
    }

    /// <summary>Clears the BIRD data from the previously selected node.</summary>
    private void ClearBirdData()
    {
        BirdSnapshot = BirdSnapshotViewModel.Empty;
        ProtocolSnapshot = BirdSnapshotViewModel.Empty;
        HasBirdStatus = false;
        BirdVersion = "—";
        RouterId = "—";
        ServerTime = "—";
        LastReconfiguration = "—";
        Uptime = "—";
        BirdRaw = string.Empty;
        HasBirdRaw = false;
        Protocols.Clear();
        ProtocolSummary = "尚未拉取协议。";
        Routes.Clear();
        HasRoutes = false;
        RouteSummary = "尚未查询路由。";
        RouteRaw = string.Empty;
        RouteTruncated = false;
    }

    /// <summary>
    /// Performs describe Operation.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <returns>The string.</returns>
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
    /// Sets the error.
    /// </summary>
    /// <param name="message">The message.</param>
    /// <param name="notify">Whether to publish a notification for the error.</param>
    private void SetError(string message, bool notify = true)
    {
        ErrorText = message;
        HasError = true;
        if (notify)
        {
            Notify("运行状态", message, NotificationSeverity.Error);
        }
    }

    /// <summary>Resets the previous error before recording an input validation failure.</summary>
    /// <param name="message">The validation error from the current form.</param>
    /// <returns>The message to display in that form.</returns>
    private string SetInputError(string message)
    {
        ClearError();
        ErrorText = message;
        HasError = true;
        return message;
    }

    /// <summary>
    /// Clears the error.
    /// </summary>
    private void ClearError()
    {
        RoutesInputError = string.Empty;
        RawCommandInputError = string.Empty;
        OperationInputError = string.Empty;
        ErrorText = string.Empty;
        HasError = false;
    }

    /// <summary>
    /// Performs value Or Dash.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    /// <returns>The string.</returns>
    private static string ValueOrDash(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "—" : value;
    }
}
