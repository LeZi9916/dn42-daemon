using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// Security and diagnostics page: SSH identity, operator permissions, <c>doctor</c>-style checks and the daemon's effective configuration.
/// </summary>
public sealed partial class SecurityViewModel : WorkspaceViewModel, IDisposable
{
    /// <summary>
    /// Defines the protocol Version Current constant.
    /// </summary>
    private const int ProtocolVersionCurrent = SshApiProtocol.Version;

    /// <summary>
    /// Backing field that stores the connection.
    /// </summary>
    private readonly IConnectionService _connection;
    /// <summary>
    /// Backing field that stores the disposed.
    /// </summary>
    private bool _disposed;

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
    private string _statusText = "连接 daemon 后可查看SSH 身份与诊断。";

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

    // Identity
    /// <summary>
    /// Backing field for the has Identity observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasIdentity;

    /// <summary>
    /// Backing field for the node Name Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _nodeNameText = "—";

    /// <summary>
    /// Backing field for the daemon Version Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _daemonVersionText = "—";

    /// <summary>
    /// Backing field for the api Version Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _apiVersionText = "—";

    /// <summary>
    /// Backing field for the protocol Version Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _protocolVersionText = "—";

    /// <summary>
    /// Backing field for the auth Methods Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _actorRoleText = "—";

    /// <summary>
    /// Backing field for the pinned Fingerprint Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _pinnedFingerprintText = "—";

    /// <summary>
    /// Backing field for the live Fingerprint Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _liveFingerprintText = "—";

    /// <summary>
    /// Backing field for the fingerprint Matches observable property.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FingerprintStatusText))]
    private bool _fingerprintMatches;

    /// <summary>
    /// Backing field for the protocol Mismatch observable property.
    /// </summary>
    [ObservableProperty]
    private bool _protocolMismatch;

    /// <summary>
    /// Backing field for the compatibility Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _compatibilityText = string.Empty;

    // Diagnostics
    /// <summary>
    /// Backing field for the diagnostics Summary observable property.
    /// </summary>
    [ObservableProperty]
    private string _diagnosticsSummary = "尚未运行诊断。";

    /// <summary>
    /// Backing field for the diagnostics Timestamp observable property.
    /// </summary>
    [ObservableProperty]
    private string _diagnosticsTimestamp = "—";

    /// <summary>
    /// Backing field for the has Diagnostics observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasDiagnostics;

    /// <summary>
    /// Backing field for the daemon Config Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _daemonConfigText = string.Empty;

    /// <summary>
    /// Backing field for the has Daemon Config observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasDaemonConfig;

    /// <summary>
    /// Initializes a new instance of the SecurityViewModel class.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public SecurityViewModel(IConnectionService connection)
    {
        ArgumentNullException.ThrowIfNull(connection);

        _connection = connection;
        _connection.ConnectionChanged += OnConnectionChanged;
        UpdateConnectionState();
    }

    /// <summary>
    /// Gets or sets the diagnostics.
    /// </summary>
    public ObservableCollection<DiagnosticRowViewModel> Diagnostics { get; } = [];

    /// <summary>
    /// Gets or sets the fingerprint Status Text.
    /// </summary>
    public string FingerprintStatusText => FingerprintMatches ? "指纹一致" : "指纹不一致";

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
    [RelayCommand(CanExecute = nameof(CanRun))]
    private void Refresh()
    {
        ClearError();
        RefreshIdentity();
        StatusText = "已刷新 SSH 连接信息。";
        Notify("安全与诊断", StatusText);
    }

    /// <summary>
    /// Performs run Diagnostics Async.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanRunDiagnostics))]
    private async Task RunDiagnosticsAsync()
    {
        IsBusy = true;
        ClearError();
        StatusText = "正在运行诊断 ...";
        try
        {
            var response = await _connection.GetDiagnosticsAsync(CancellationToken.None);
            Diagnostics.Clear();
            foreach (var check in response.Checks)
            {
                Diagnostics.Add(new DiagnosticRowViewModel(check));
            }

            HasDiagnostics = true;
            var errors = response.Checks.Count(static check => string.Equals(check.Status, DiagnosticStatus.Error, StringComparison.Ordinal));
            var warnings = response.Checks.Count(static check => string.Equals(check.Status, DiagnosticStatus.Warning, StringComparison.Ordinal));
            DiagnosticsSummary = errors == 0 && warnings == 0
                ? "全部检查通过。"
                : $"{errors.ToString(CultureInfo.InvariantCulture)} 个错误 · {warnings.ToString(CultureInfo.InvariantCulture)} 个注意";
            DiagnosticsTimestamp = ViewModelFormat.Time(response.GeneratedAt);

            var config = await _connection.GetDaemonConfigAsync(CancellationToken.None);
            DaemonConfigText = DaemonConfigFormatter.Format(config);
            HasDaemonConfig = true;
            StatusText = "诊断完成。";
            Notify("安全与诊断", DiagnosticsSummary);
        }
        catch (Exception exception)
        {
            SetError("运行诊断失败：" + ConnectionErrors.Describe(exception));
            StatusText = "诊断失败。";
        }
        finally
        {
            IsBusy = false;
            RefreshCommands();
        }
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
    /// Determines whether run.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanRun()
    {
        return IsConnected && !IsBusy;
    }

    /// <summary>Checks whether the connected user can run daemon diagnostics.</summary>
    /// <returns>Whether the active SSH identity is an administrator.</returns>
    private bool CanRunDiagnostics()
    {
        return CanRun() && _connection.ActiveIdentity?.Role == TrustRole.Admin;
    }

    /// <summary>
    /// Refreshes the commands.
    /// </summary>
    private void RefreshCommands()
    {
        RefreshCommand.NotifyCanExecuteChanged();
        RunDiagnosticsCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Refreshes the identity.
    /// </summary>
    private void RefreshIdentity()
    {
        var identity = _connection.ActiveIdentity;
        if (identity is null)
        {
            HasIdentity = false;
            NodeNameText = string.IsNullOrWhiteSpace(_connection.NodeName) ? "—" : _connection.NodeName;
            DaemonVersionText = "—";
            ApiVersionText = "—";
            ProtocolVersionText = "—";
            ActorRoleText = "—";
            PinnedFingerprintText = "—";
            LiveFingerprintText = "—";
            FingerprintMatches = false;
            ProtocolMismatch = false;
            CompatibilityText = "会话建立后可用。";
            return;
        }

        HasIdentity = true;
        NodeNameText = string.IsNullOrWhiteSpace(identity.NodeName) ? "—" : identity.NodeName;
        DaemonVersionText = string.IsNullOrWhiteSpace(identity.DaemonVersion) ? "—" : identity.DaemonVersion;
        ApiVersionText = "v2";
        ProtocolVersionText = identity.ProtocolVersion.ToString(CultureInfo.InvariantCulture);
        ActorRoleText = identity.Actor + " · " + (identity.Role == TrustRole.Admin ? "管理员" : "只读");

        var pinned = _connection.ActiveProfile?.SshHostKeyFingerprint ?? string.Empty;
        var live = _connection.Fingerprint;
        PinnedFingerprintText = pinned.Length == 0 ? "—" : pinned;
        LiveFingerprintText = live.Length == 0 ? "—" : live;
        FingerprintMatches = pinned.Length > 0 && string.Equals(pinned, live, StringComparison.Ordinal);
        OnPropertyChanged(nameof(FingerprintStatusText));

        ProtocolMismatch = identity.ProtocolVersion != ProtocolVersionCurrent;
        if (ProtocolMismatch)
        {
            CompatibilityText =
                $"daemon 协议版本 {identity.ProtocolVersion.ToString(CultureInfo.InvariantCulture)} 与客户端（{ProtocolVersionCurrent.ToString(CultureInfo.InvariantCulture)}）不一致，请升级较旧的一侧。";
        }
        else
        {
            CompatibilityText = "协议与 API 版本一致。";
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
        ConnectionSummary = IsConnected
            ? "已连接 " + (string.IsNullOrWhiteSpace(_connection.NodeName) ? "daemon" : _connection.NodeName)
            : "未连接 daemon";
        RefreshIdentity();
        if (!IsConnected)
        {
            Diagnostics.Clear();
            HasDiagnostics = false;
            DaemonConfigText = string.Empty;
            HasDaemonConfig = false;
            StatusText = "连接已断开，无法读取身份与诊断。";
        }

        RefreshCommands();
    }

    /// <summary>
    /// Sets the error.
    /// </summary>
    /// <param name="message">The message.</param>
    private void SetError(string message)
    {
        ErrorText = message;
        Notify("安全与诊断", message, NotificationSeverity.Error);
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
}
