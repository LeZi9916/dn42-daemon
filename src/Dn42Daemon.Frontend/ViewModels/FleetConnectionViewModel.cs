using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// Manages the active project's local SSH profile and connection for a selected node.
/// </summary>
public sealed partial class FleetConnectionViewModel : ObservableObject, IDisposable
{
    /// <summary>The connection service shared by the fleet pages.</summary>
    private readonly IConnectionService _connection;

    /// <summary>The project's local connection profile store.</summary>
    private readonly ConnectionProfileStore _profiles;

    /// <summary>The dialog service used to select a local SSH key file.</summary>
    private readonly IDialogService _dialogs;

    /// <summary>Tracks whether the view model has been disposed.</summary>
    private bool _disposed;

    /// <summary>The current selection in the project fleet.</summary>
    private NodeItemViewModel? _selectedNode;

    /// <summary>The ephemeral passphrase for the selected private key.</summary>
    [ObservableProperty]
    private string _passphrase = string.Empty;

    /// <summary>The local profile form's SSH host.</summary>
    [ObservableProperty]
    private string _sshHost = string.Empty;

    /// <summary>The local profile form's SSH account.</summary>
    [ObservableProperty]
    private string _sshUser = string.Empty;

    /// <summary>The local profile form's SSH port.</summary>
    [ObservableProperty]
    private string _sshPortText = "22";

    /// <summary>The local profile form's verified SSH host-key fingerprint.</summary>
    [ObservableProperty]
    private string _sshHostKeyFingerprint = string.Empty;

    /// <summary>The local profile form's optional private key path.</summary>
    [ObservableProperty]
    private string _sshPrivateKeyPath = string.Empty;

    /// <summary>The local profile form's optional agent key fingerprint.</summary>
    [ObservableProperty]
    private string _sshAgentKeyFingerprint = string.Empty;

    /// <summary>Whether the local profile form is visible.</summary>
    [ObservableProperty]
    private bool _isEditing;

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
    /// <param name="dialogs">The local file selection service.</param>
    public FleetConnectionViewModel(IConnectionService connection, ConnectionProfileStore profiles, IDialogService dialogs)
    {
        _connection = connection;
        _profiles = profiles;
        _dialogs = dialogs;
        _connection.ConnectionChanged += OnConnectionChanged;
    }

    /// <summary>Raised when the selected node's local SSH profile is saved.</summary>
    public event EventHandler? ProfileChanged;

    /// <summary>Gets the node currently selected in the fleet.</summary>
    public string NodeName => _selectedNode?.Name ?? "未选择节点";

    /// <summary>Gets a value indicating whether an error is displayed.</summary>
    public bool HasError => ErrorText.Length > 0;

    /// <summary>Gets a value indicating whether the node can be connected.</summary>
    public bool CanConnect => _selectedNode is not null && !IsConnected && !IsBusy && !IsEditing &&
                              _profiles.Find(NodeName) is { SshHostKeyFingerprint.Length: > 0 };

    /// <summary>Gets the user-facing connection state.</summary>
    public string ConnectionStateText => IsConnected ? "已连接" : "未连接";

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
            Passphrase = string.Empty;
            ErrorText = string.Empty;
            IsEditing = false;
        }

        _selectedNode = node;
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

    /// <summary>Opens the local SSH profile editor for the selected node.</summary>
    [RelayCommand]
    private void EditProfile()
    {
        if (_selectedNode is null || IsBusy)
        {
            return;
        }

        var profile = _profiles.Find(NodeName);
        SshHost = profile?.SshHost ?? string.Empty;
        SshUser = profile?.SshUser ?? string.Empty;
        SshPortText = (profile?.SshPort ?? 22).ToString(CultureInfo.InvariantCulture);
        SshHostKeyFingerprint = profile?.SshHostKeyFingerprint ?? string.Empty;
        SshPrivateKeyPath = profile?.SshPrivateKeyPath ?? string.Empty;
        SshAgentKeyFingerprint = profile?.SshAgentKeyFingerprint ?? string.Empty;
        ErrorText = string.Empty;
        IsEditing = true;
        Refresh();
    }

    /// <summary>Prompts for a private key on this computer.</summary>
    /// <returns>A task representing the file selection.</returns>
    [RelayCommand]
    private async Task BrowsePrivateKeyAsync()
    {
        var scope = _profiles.StorePath;
        var nodeName = _selectedNode?.Name;
        try
        {
            var path = await _dialogs.PickFileAsync("选择本机 SSH 私钥", SshPrivateKeyPath);
            if (path is not null && IsEditing &&
                string.Equals(nodeName, _selectedNode?.Name, StringComparison.Ordinal) &&
                string.Equals(scope, _profiles.StorePath, StringComparison.Ordinal))
            {
                SshPrivateKeyPath = path;
                SshAgentKeyFingerprint = string.Empty;
            }
        }
        catch (Exception exception)
        {
            ErrorText = ConnectionErrors.Describe(exception);
        }
    }

    /// <summary>Closes the local editor without writing changes.</summary>
    [RelayCommand]
    private void CancelProfile()
    {
        IsEditing = false;
        ErrorText = string.Empty;
        Refresh();
    }

    /// <summary>Stores a locally reviewed SSH profile and disconnects the previous target.</summary>
    /// <returns>A task representing the local change and disconnection.</returns>
    [RelayCommand]
    private async Task SaveProfileAsync()
    {
        if (_selectedNode is null || IsBusy)
        {
            return;
        }

        var nodeName = _selectedNode.Name;
        var host = SshHost.Trim();
        var user = SshUser.Trim();
        var pin = SshHostKeyFingerprint.Trim();
        var privateKeyPath = Environment.ExpandEnvironmentVariables(SshPrivateKeyPath.Trim());
        var agentPin = SshAgentKeyFingerprint.Trim();
        if (Uri.CheckHostName(host) == UriHostNameType.Unknown || user.Length == 0 || user.Any(char.IsWhiteSpace) ||
            !int.TryParse(SshPortText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port) ||
            port is < 1 or > 65_535)
        {
            ErrorText = "请填写有效的 SSH 主机、用户名和端口。";
            return;
        }

        if (!IsValidFingerprint(pin))
        {
            ErrorText = "请填写已通过独立渠道核对的 SSH 主机 SHA256 指纹。";
            return;
        }

        var usesPrivateKey = privateKeyPath.Length > 0;
        var usesAgent = agentPin.Length > 0;
        if (usesPrivateKey == usesAgent ||
            usesPrivateKey && (!Path.IsPathFullyQualified(privateKeyPath) || !File.Exists(privateKeyPath)) ||
            usesAgent && !IsValidFingerprint(agentPin))
        {
            ErrorText = "请选择一个存在的私钥文件，或填写一个 SSH agent 密钥的 SHA256 指纹。";
            return;
        }

        IsBusy = true;
        try
        {
            var scope = _profiles.StorePath;
            await _connection.DisconnectAsync(nodeName);
            if (!string.Equals(scope, _profiles.StorePath, StringComparison.Ordinal))
            {
                return;
            }

            _profiles.SaveProfile(new ConnectionProfileModel
            {
                NodeName = nodeName,
                SshHost = host,
                SshUser = user,
                SshPort = port,
                SshHostKeyFingerprint = pin,
                SshPrivateKeyPath = privateKeyPath,
                SshAgentKeyFingerprint = agentPin
            });
            IsEditing = false;
            ErrorText = string.Empty;
            StatusText = "已保存本机 SSH 配置。";
            ProfileChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ErrorText = ConnectionErrors.Describe(exception);
        }
        finally
        {
            IsBusy = false;
            Refresh();
        }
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
    [RelayCommand]
    private async Task DisconnectAsync()
    {
        if (_selectedNode is null || !IsConnected || IsBusy)
        {
            return;
        }

        try
        {
            await _connection.DisconnectAsync(_selectedNode.Name);
            StatusText = "已断开 SSH 连接。";
        }
        finally
        {
            Passphrase = string.Empty;
            Refresh();
        }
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

        IsBusy = true;
        ErrorText = string.Empty;
        Refresh();
        try
        {
            if (testOnly)
            {
                await _connection.TestAsync(profile, Passphrase, cancellationToken);
            }
            else
            {
                await _connection.ConnectAsync(profile, Passphrase, cancellationToken);
                if (string.Equals(_selectedNode?.Name, profile.NodeName, StringComparison.Ordinal))
                {
                    _connection.SetActiveNode(profile.NodeName);
                }
                else
                {
                    _connection.SetActiveNode(null);
                }
            }

            StatusText = (testOnly ? "SSH 连接测试通过：" : "已连接 ") + profile.NodeName + "。";
        }
        catch (Exception exception)
        {
            ErrorText = ConnectionErrors.Describe(exception);
            StatusText = "SSH 连接失败。";
        }
        finally
        {
            Passphrase = string.Empty;
            IsBusy = false;
            Refresh();
        }
    }

    /// <summary>
    /// Validates the canonical OpenSSH SHA-256 fingerprint format.
    /// </summary>
    /// <param name="fingerprint">The fingerprint to validate.</param>
    /// <returns>Whether it contains a canonical 32-byte digest.</returns>
    private static bool IsValidFingerprint(string fingerprint)
    {
        if (fingerprint.Length != 50 || !fingerprint.StartsWith("SHA256:", StringComparison.Ordinal))
        {
            return false;
        }

        Span<byte> digest = stackalloc byte[32];
        return Convert.TryFromBase64String(fingerprint[7..] + "=", digest, out var written) &&
               written == digest.Length &&
               string.Equals(fingerprint[7..], Convert.ToBase64String(digest).TrimEnd('='), StringComparison.Ordinal);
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
    }

    /// <summary>Stops observing the connection service.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Passphrase = string.Empty;
        _connection.ConnectionChanged -= OnConnectionChanged;
    }
}
