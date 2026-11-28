using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Diagnostics;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// Manages the active project's local SSH profile and connection for a selected node.
/// </summary>
public sealed partial class FleetConnectionViewModel : WorkspaceViewModel, IDisposable
{
    /// <summary>The connection service shared by the fleet pages.</summary>
    private readonly IConnectionService _connection;

    /// <summary>The project's local connection profile store.</summary>
    private readonly ConnectionProfileStore _profiles;

    /// <summary>The dialog service used to unlock a local SSH key.</summary>
    private readonly IDialogService _dialogs;

    /// <summary>Tracks whether the view model has been disposed.</summary>
    private bool _disposed;

    /// <summary>The current selection in the project fleet.</summary>
    private NodeItemViewModel? _selectedNode;

    /// <summary>The pending connection or passphrase prompt.</summary>
    private CancellationTokenSource? _attempt;

    /// <summary>The profile being used by the pending attempt.</summary>
    private ConnectionProfileModel? _attemptProfile;

    /// <summary>The project store of the pending attempt.</summary>
    private string? _attemptScope;

    /// <summary>Whether an operation is in progress.</summary>
    [ObservableProperty]
    private bool _isBusy;

    /// <summary>Whether the selected node has an open SSH connection.</summary>
    [ObservableProperty]
    private bool _isConnected;

    /// <summary>The current connection status message.</summary>
    [ObservableProperty]
    private string _statusText = "选择一个节点查看连接配置。";

    /// <summary>The current connection error.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorText = string.Empty;

    /// <summary>
    /// Initializes a fleet connection editor.
    /// </summary>
    /// <param name="connection">The connection owner.</param>
    /// <param name="profiles">The local profile store.</param>
    /// <param name="dialogs">The passphrase prompt service.</param>
    public FleetConnectionViewModel(IConnectionService connection, ConnectionProfileStore profiles, IDialogService dialogs)
    {
        _connection = connection;
        _profiles = profiles;
        _dialogs = dialogs;
        _connection.ConnectionChanged += OnConnectionChanged;
    }

    /// <summary>Gets the node currently selected in the fleet.</summary>
    public string NodeName => _selectedNode?.Name ?? "未选择节点";

    /// <summary>Gets a value indicating whether an error is displayed.</summary>
    public bool HasError => ErrorText.Length > 0;

    /// <summary>Gets a value indicating whether the node can be connected.</summary>
    public bool CanConnect => _selectedNode is not null && !IsConnected && !IsBusy &&
                              _profiles.Find(NodeName) is { SshHostKeyFingerprint.Length: > 0 };

    /// <summary>Gets the user-facing connection state.</summary>
    public string ConnectionStateText => IsBusy ? "连接处理中…" : IsConnected ? "已连接" : "未连接";

    /// <summary>Gets the locally approved address.</summary>
    public string AddressText => _profiles.Find(NodeName) is { } profile
        ? NodeEndpoint.Describe(profile)
        : NodeEndpoint.NotConfigured;

    /// <summary>Gets the locally pinned host fingerprint.</summary>
    public string FingerprintText => _profiles.Find(NodeName)?.SshHostKeyFingerprint ?? "—";

    /// <summary>Gets the type of locally selected client key.</summary>
    public string KeySourceText => _profiles.Find(NodeName) is { } profile
        ? profile.SshAgentKeyFingerprint.Length == 0 ? "本机私钥文件" : "本机 SSH agent"
        : "—";

    /// <summary>
    /// Changes the fleet selection and refreshes its local connection status.
    /// </summary>
    /// <param name="node">The current selection.</param>
    public void Load(NodeItemViewModel? node)
    {
        if (!string.Equals(_selectedNode?.Name, node?.Name, StringComparison.Ordinal))
        {
            ErrorText = string.Empty;
        }

        _selectedNode = node;
        if (_attemptProfile is { } profile && !IsCurrentAttempt(_attemptScope!, profile))
        {
            _attempt?.Cancel();
        }

        if (node is not null && _connection.IsNodeConnected(node.Name))
        {
            _connection.SetActiveNode(node.Name);
        }
        else
        {
            _connection.SetActiveNode(null);
        }

        Refresh();
        StatusText = node is null
            ? "选择一个节点查看连接配置。"
            : IsConnected ? "当前节点已连接。" : "使用本机 SSH 配置连接此节点。";
    }

    /// <summary>Opens an SSH connection to the selected node.</summary>
    /// <param name="cancellationToken">Cancels the connection attempt.</param>
    /// <returns>A task representing the connection attempt.</returns>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task ConnectAsync(CancellationToken cancellationToken)
    {
        return RunConnectionAsync(testOnly: false, cancellationToken);
    }

    /// <summary>Verifies the locally configured SSH connection without retaining it.</summary>
    /// <param name="cancellationToken">Cancels the connection attempt.</param>
    /// <returns>A task representing the verification attempt.</returns>
    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task TestAsync(CancellationToken cancellationToken)
    {
        return RunConnectionAsync(testOnly: true, cancellationToken);
    }

    /// <summary>Closes the selected node's SSH connection.</summary>
    /// <returns>A task representing the disconnection.</returns>
    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private async Task DisconnectAsync()
    {
        if (_selectedNode is null || !IsConnected || IsBusy)
        {
            return;
        }

        var nodeName = _selectedNode.Name;
        try
        {
            await _connection.DisconnectAsync(nodeName);
            StatusText = "已断开 SSH 连接。";
            Notify("SSH 连接", $"已断开 {nodeName} 的 SSH 连接。");
        }
        catch (Exception exception)
        {
            Notify("SSH 连接", ConnectionErrors.Describe(exception), NotificationSeverity.Error);
        }
        finally
        {
            Refresh();
        }
    }

    /// <summary>Gets whether the selected node has a connection that can be closed.</summary>
    /// <returns>True for an open, idle connection.</returns>
    private bool CanDisconnect()
    {
        return IsConnected && !IsBusy;
    }

    /// <summary>
    /// Checks whether the selected node has a saved profile and is eligible to connect.
    /// </summary>
    /// <returns>Whether a connection attempt can begin.</returns>
    private bool CanStart()
    {
        return CanConnect;
    }

    /// <summary>
    /// Runs a connection attempt using only the current project's locally configured profile.
    /// </summary>
    /// <param name="testOnly">Whether to close the channel immediately after verification.</param>
    /// <param name="cancellationToken">Cancels the connection attempt.</param>
    /// <returns>A task representing the attempt.</returns>
    private async Task RunConnectionAsync(bool testOnly, CancellationToken cancellationToken)
    {
        if (!CanConnect || _profiles.Find(NodeName) is not { } profile)
        {
            return;
        }

        var scope = _profiles.StorePath;
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _attempt = attempt;
        _attemptProfile = profile;
        _attemptScope = scope;
        IsBusy = true;
        ErrorText = string.Empty;
        Refresh();
        string? passphrase = null;
        try
        {
            try
            {
                await ConnectOrTestAsync(profile, testOnly, null, attempt.Token);
            }
            catch (DaemonClientException exception) when (
                exception.Code == "ssh_key_passphrase_required" && profile.SshPrivateKeyPath.Length > 0)
            {
                if (attempt.IsCancellationRequested || !IsCurrentAttempt(scope, profile))
                {
                    return;
                }

                Debug.WriteLine("SSH connection requires a local private key passphrase.");
                passphrase = await _dialogs.PromptSshPassphraseAsync(profile.NodeName, attempt.Token);
                if (passphrase is null || attempt.IsCancellationRequested || !IsCurrentAttempt(scope, profile))
                {
                    return;
                }

                await ConnectOrTestAsync(profile, testOnly, passphrase, attempt.Token);
            }

            if (attempt.IsCancellationRequested || !IsCurrentAttempt(scope, profile))
            {
                return;
            }

            if (!testOnly)
            {
                _connection.SetActiveNode(profile.NodeName);
            }

            StatusText = (testOnly ? "SSH 连接测试通过：" : "已连接 ") + profile.NodeName + "。";
            Trace.TraceInformation(testOnly ? "SSH connection test succeeded." : "SSH connection established.");
            Notify("SSH 连接", StatusText);
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested)
        {
            // Closing the prompt or changing its target cancels the attempt.
        }
        catch (Exception exception)
        {
            if (!attempt.IsCancellationRequested && IsCurrentAttempt(scope, profile))
            {
                ErrorText = ConnectionErrors.Describe(exception);
                StatusText = "SSH 连接失败。";
                Trace.TraceWarning("{0} failed: {1}.", testOnly ? "SSH connection test" : "SSH connection",
                    (exception as DaemonClientException)?.Code ?? exception.GetType().Name);
                Notify("SSH 连接", $"{profile.NodeName}：{ErrorText}", NotificationSeverity.Error);
            }
        }
        finally
        {
            passphrase = null;
            _attempt = null;
            _attemptScope = null;
            _attemptProfile = null;
            IsBusy = false;
            Refresh();
        }
    }

    /// <summary>Checks whether the connection still targets the same enrolled profile.</summary>
    /// <param name="scope">The originating project store path.</param>
    /// <param name="profile">The original connection target.</param>
    /// <returns>True when the project, node and enrolled profile still match.</returns>
    private bool IsCurrentAttempt(string scope, ConnectionProfileModel profile)
    {
        return string.Equals(scope, _profiles.StorePath, StringComparison.Ordinal) &&
               string.Equals(_selectedNode?.Name, profile.NodeName, StringComparison.Ordinal) &&
               _profiles.Find(profile.NodeName) == profile;
    }

    /// <summary>Uses the same enrollment and passphrase for test and retained connections.</summary>
    /// <param name="profile">The locally enrolled connection target.</param>
    /// <param name="testOnly">Whether to close the connection after verification.</param>
    /// <param name="passphrase">The optional transient key passphrase.</param>
    /// <param name="cancellationToken">Cancels the connection.</param>
    /// <returns>A task representing the connection attempt.</returns>
    private Task<DaemonInfoResponse> ConnectOrTestAsync(
        ConnectionProfileModel profile,
        bool testOnly,
        string? passphrase,
        CancellationToken cancellationToken)
    {
        return testOnly
            ? _connection.TestAsync(profile, passphrase, cancellationToken)
            : _connection.ConnectAsync(profile, passphrase, cancellationToken);
    }

    /// <summary>
    /// Refreshes the connection state after a session change.
    /// </summary>
    /// <param name="sender">The connection service.</param>
    /// <param name="eventArgs">The change notification.</param>
    private void OnConnectionChanged(object? sender, EventArgs eventArgs)
    {
        Refresh();
    }

    /// <summary>Updates the visible connection state and available commands.</summary>
    private void Refresh()
    {
        IsConnected = _selectedNode is not null && _connection.IsNodeConnected(_selectedNode.Name);
        OnPropertyChanged(nameof(NodeName));
        OnPropertyChanged(nameof(AddressText));
        OnPropertyChanged(nameof(FingerprintText));
        OnPropertyChanged(nameof(KeySourceText));
        OnPropertyChanged(nameof(ConnectionStateText));
        OnPropertyChanged(nameof(CanConnect));
        ConnectCommand.NotifyCanExecuteChanged();
        TestCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Stops observing the connection service.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _attempt?.Cancel();
        _connection.ConnectionChanged -= OnConnectionChanged;
    }
}
