using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Security.Pgp;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// View model that manages connection state and user interactions.
    /// </summary>
    public sealed partial class ConnectionViewModel : ObservableObject, IDisposable
    {
        /// <summary>
        /// Backing field that stores the connection.
        /// </summary>
        private readonly IConnectionService _connection;
        /// <summary>
        /// Backing field that stores the dialogs.
        /// </summary>
        private readonly IDialogService _dialogs;
        /// <summary>
        /// Backing field that stores the store.
        /// </summary>
        private readonly ConnectionProfileStore _store;
        /// <summary>
        /// Backing field that stores the auth Methods.
        /// </summary>
        private readonly IReadOnlyList<AuthMethodOption> _authMethods = AuthMethodOption.All;
        /// <summary>
        /// Backing field that stores the suppress Profile Selection.
        /// </summary>
        private bool _suppressProfileSelection;
        /// <summary>
        /// Backing field that stores the disposed.
        /// </summary>
        private bool _disposed;

        /// <summary>
        /// Backing field for the node Name observable property.
        /// </summary>
        [ObservableProperty]
        private string _nodeName = string.Empty;

        /// <summary>
        /// Backing field for the base Url observable property.
        /// </summary>
        [ObservableProperty]
        private string _baseUrl = ConnectionProfileModel.DefaultBaseUrl;

        /// <summary>
        /// Backing field for the use Ssh Tunnel observable property.
        /// </summary>
        [ObservableProperty]
        private bool _useSshTunnel;

        /// <summary>
        /// Backing field for the ssh Host observable property.
        /// </summary>
        [ObservableProperty]
        private string _sshHost = string.Empty;

        /// <summary>
        /// Backing field for the ssh User observable property.
        /// </summary>
        [ObservableProperty]
        private string _sshUser = string.Empty;

        /// <summary>
        /// Backing field for the ssh Port Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _sshPortText = ConnectionProfileModel.DefaultSshPort.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Backing field for the remote Port Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _remotePortText = ConnectionProfileModel.DefaultRemotePort.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Backing field for the ssh Principal observable property.
        /// </summary>
        [ObservableProperty]
        private string _sshPrincipal = string.Empty;

        /// <summary>
        /// Backing field for the ssh Private Key Path observable property.
        /// </summary>
        [ObservableProperty]
        private string _sshPrivateKeyPath = string.Empty;

        /// <summary>
        /// Backing field for the pinned Fingerprint observable property.
        /// </summary>
        [ObservableProperty]
        private string _pinnedFingerprint = string.Empty;

        /// <summary>
        /// Backing field for the pinned Public Key observable property.
        /// </summary>
        [ObservableProperty]
        private string _pinnedPublicKey = string.Empty;

        /// <summary>
        /// Backing field for the pinned Public Key Path observable property.
        /// </summary>
        [ObservableProperty]
        private string _pinnedPublicKeyPath = string.Empty;

        /// <summary>
        /// Backing field for the admin Secret Key Path observable property.
        /// </summary>
        [ObservableProperty]
        private string _adminSecretKeyPath = string.Empty;

        /// <summary>
        /// Backing field for the passphrase observable property.
        /// </summary>
        [ObservableProperty]
        private string _passphrase = string.Empty;

        /// <summary>
        /// Backing field for the selected Auth Method observable property.
        /// </summary>
        [ObservableProperty]
        private AuthMethodOption? _selectedAuthMethod;

        /// <summary>
        /// Backing field for the selected Saved Profile observable property.
        /// </summary>
        [ObservableProperty]
        private string? _selectedSavedProfile;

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
        /// Backing field for the connection State Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _connectionStateText = "未连接";

        /// <summary>
        /// Backing field for the connected Node Name observable property.
        /// </summary>
        [ObservableProperty]
        private string _connectedNodeName = "—";

        /// <summary>
        /// Backing field for the connected Fingerprint observable property.
        /// </summary>
        [ObservableProperty]
        private string _connectedFingerprint = "—";

        /// <summary>
        /// Backing field for the connected Nodes Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _connectedNodesText = "—";

        /// <summary>
        /// Backing field for the status Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _statusText = "尚未连接 daemon。连接成功后配置会保存在本机（不含口令与私钥内容）。";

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
        /// Initializes a new instance of the ConnectionViewModel class.
        /// </summary>
        /// <param name="connection">The connection.</param>
        /// <param name="dialogs">The dialogs.</param>
        /// <param name="store">The store.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public ConnectionViewModel(
            IConnectionService connection,
            IDialogService dialogs,
            ConnectionProfileStore store)
        {
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(dialogs);
            ArgumentNullException.ThrowIfNull(store);

            _connection = connection;
            _dialogs = dialogs;
            _store = store;
            _connection.ConnectionChanged += OnConnectionChanged;

            SelectedAuthMethod = AuthMethodOption.Find(AuthenticationMethod.OpenPgp);
            LoadSavedProfiles();
            UpdateConnectionState();
        }

        /// <summary>
        /// Gets or sets the saved Profiles.
        /// </summary>
        public ObservableCollection<string> SavedProfiles { get; } = [];

        /// <summary>
        /// Gets or sets the auth Methods.
        /// </summary>
        public IReadOnlyList<AuthMethodOption> AuthMethods => _authMethods;

        /// <summary>
        /// Gets or sets the store Path.
        /// </summary>
        public string StorePath => _store.StorePath;

        /// <summary>
        /// Gets a value indicating whether open Pgp is active.
        /// </summary>
        public bool IsOpenPgp => SelectedAuthMethod?.Method != AuthenticationMethod.Ssh;

        /// <summary>
        /// Gets a value indicating whether ssh is active.
        /// </summary>
        public bool IsSsh => SelectedAuthMethod?.Method == AuthenticationMethod.Ssh;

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
        /// Builds the persisted profile from the form. Secrets are never copied into it.
        /// </summary>
        public bool TryCreateProfile(out ConnectionProfileModel? profile)
        {
            profile = null;
            ClearError();

            var nodeName = NodeName.Trim();
            if (string.IsNullOrWhiteSpace(nodeName))
            {
                SetError("请填写节点名称，例如 cn1。节点名称必须与 daemon 上报的名称一致。");
                return false;
            }

            if (!TryParsePort(SshPortText, "SSH 端口", out var sshPort) ||
                !TryParsePort(RemotePortText, "远程 daemon 端口", out var remotePort))
            {
                return false;
            }

            if (UseSshTunnel)
            {
                if (string.IsNullOrWhiteSpace(SshHost) || string.IsNullOrWhiteSpace(SshUser))
                {
                    SetError("使用 SSH 隧道时必须填写 SSH 主机与用户名。");
                    return false;
                }
            }
            else if (!Uri.TryCreate(BaseUrl.Trim(), UriKind.Absolute, out var address) ||
                     (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
            {
                SetError("节点地址格式无效。请输入类似 http://127.0.0.1:8787/ 的 http/https 地址。");
                return false;
            }

            if (string.IsNullOrWhiteSpace(PinnedFingerprint))
            {
                SetError("固定 PGP 指纹不能为空：连接前必须固定节点指纹，才能校验 daemon 身份。");
                return false;
            }

            var authMethod = SelectedAuthMethod?.Method ?? AuthenticationMethod.OpenPgp;
            if (authMethod == AuthenticationMethod.OpenPgp)
            {
                if (string.IsNullOrWhiteSpace(AdminSecretKeyPath) || !File.Exists(AdminSecretKeyPath))
                {
                    SetError("管理 PGP 私钥文件不存在，请选择导出的私钥文件（.asc/.pgp）。");
                    return false;
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(SshPrincipal))
                {
                    SetError("SSH 认证需要填写 principal（通常与 daemon 信任的 SSH 身份一致）。");
                    return false;
                }

                if (string.IsNullOrWhiteSpace(SshPrivateKeyPath) || !File.Exists(SshPrivateKeyPath))
                {
                    SetError("SSH 私钥文件不存在，请选择可用的私钥文件。");
                    return false;
                }
            }

            profile = new ConnectionProfileModel
            {
                NodeName = nodeName,
                BaseUrl = UseSshTunnel ? ConnectionProfileModel.DefaultBaseUrl : BaseUrl.Trim(),
                UseSshTunnel = UseSshTunnel,
                SshHost = SshHost.Trim(),
                SshUser = SshUser.Trim(),
                SshPort = sshPort,
                RemotePort = remotePort,
                SshPrincipal = SshPrincipal.Trim(),
                SshPrivateKeyPath = SshPrivateKeyPath.Trim(),
                AuthenticationMethod = authMethod,
                PinnedPgpFingerprint = NormalizeFingerprint(PinnedFingerprint),
                PinnedPgpPublicKeyArmored = PinnedPublicKey.Trim(),
                AdminSecretKeyPath = AdminSecretKeyPath.Trim()
            };
            return true;
        }

        /// <summary>
        /// Performs connect Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand(CanExecute = nameof(CanStartConnection))]
        private async Task ConnectAsync()
        {
            if (!TryCreateProfile(out var profile) || profile is null)
            {
                return;
            }

            if (!TryCreateIdentity(profile, out var identity))
            {
                ClearPassphrase();
                return;
            }

            IsBusy = true;
            StatusText = "正在连接 " + profile.NodeName + " ...";
            try
            {
                var response = await _connection.ConnectAsync(profile, identity!, CancellationToken.None);
                UpdateConnectionState();
                LoadSavedProfiles(profile.NodeName);
                ClearError();
                StatusText = $"已连接 {response.NodeName}，节点指纹 {ShortenFingerprint(response.PgpFingerprint)}。";
            }
            catch (Exception exception)
            {
                SetError(ConnectionErrors.Describe(exception));
                StatusText = "连接失败。";
            }
            finally
            {
                ClearPassphrase();
                UpdateConnectionState();
                IsBusy = false;
                RefreshCommands();
            }
        }

        /// <summary>
        /// Performs test Connection Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand(CanExecute = nameof(CanStartConnection))]
        private async Task TestConnectionAsync()
        {
            if (!TryCreateProfile(out var profile) || profile is null)
            {
                return;
            }

            if (!TryCreateIdentity(profile, out var identity))
            {
                ClearPassphrase();
                return;
            }

            IsBusy = true;
            StatusText = "正在测试连接 " + profile.NodeName + " ...";
            try
            {
                var response = await _connection.TestAsync(profile, identity!, CancellationToken.None);
                LoadSavedProfiles(profile.NodeName);
                StatusText = $"连接测试通过：{response.NodeName} · 指纹 {ShortenFingerprint(response.PgpFingerprint)}。";
                ClearError();
            }
            catch (Exception exception)
            {
                SetError(ConnectionErrors.Describe(exception));
                StatusText = "连接测试失败。";
            }
            finally
            {
                ClearPassphrase();
                IsBusy = false;
                RefreshCommands();
            }
        }

        /// <summary>
        /// Performs disconnect Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand(CanExecute = nameof(CanDisconnect))]
        private async Task DisconnectAsync()
        {
            IsBusy = true;
            StatusText = "正在断开 ...";
            try
            {
                await _connection.DisconnectAsync();
                UpdateConnectionState();
                StatusText = "已断开连接。";
                ClearError();
            }
            catch (Exception exception)
            {
                SetError(ConnectionErrors.Describe(exception));
                StatusText = "断开连接失败。";
            }
            finally
            {
                ClearPassphrase();
                IsBusy = false;
                RefreshCommands();
            }
        }

        /// <summary>
        /// Performs browse Admin Secret Key Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand]
        private async Task BrowseAdminSecretKeyAsync()
        {
            var path = await PickFileAsync("选择管理 PGP 私钥文件", AdminSecretKeyPath);
            if (path is not null)
            {
                AdminSecretKeyPath = path;
                StatusText = "已选择 PGP 私钥文件；口令只会在内存中使用，连接后立即清除。";
            }
        }

        /// <summary>
        /// Performs browse Ssh Private Key Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand]
        private async Task BrowseSshPrivateKeyAsync()
        {
            var path = await PickFileAsync("选择 SSH 私钥文件", SshPrivateKeyPath);
            if (path is not null)
            {
                SshPrivateKeyPath = path;
                StatusText = "已选择 SSH 私钥文件；签名由 ssh-keygen 完成。";
            }
        }

        /// <summary>
        /// Performs browse Pinned Public Key Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand]
        private async Task BrowsePinnedPublicKeyAsync()
        {
            var path = await PickFileAsync("选择节点 PGP 公钥文件", PinnedPublicKeyPath);
            if (path is null)
            {
                return;
            }

            try
            {
                var armored = await File.ReadAllTextAsync(path);
                var key = PgpPublicKeyMaterial.Import(armored);
                PinnedPublicKey = armored.Trim();
                PinnedPublicKeyPath = path;
                var normalized = NormalizeFingerprint(key.Fingerprint);
                if (string.IsNullOrWhiteSpace(PinnedFingerprint))
                {
                    PinnedFingerprint = normalized;
                    StatusText = "已导入公钥并填入固定指纹：" + ShortenFingerprint(normalized) + "。请与节点管理员核对指纹。";
                }
                else if (!string.Equals(NormalizeFingerprint(PinnedFingerprint), normalized, StringComparison.Ordinal))
                {
                    SetError("导入的公钥指纹与已填写的固定指纹不一致。请确认公钥文件与固定指纹来自同一个节点。");
                    StatusText = "公钥与固定指纹不一致。";
                }
                else
                {
                    StatusText = "已导入公钥，指纹与固定指纹一致。";
                    ClearError();
                }
            }
            catch (Exception exception)
            {
                SetError("导入节点公钥失败：" + ConnectionErrors.Describe(exception));
            }
        }

        /// <summary>
        /// Handles the selected Auth Method Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnSelectedAuthMethodChanged(AuthMethodOption? value)
        {
            OnPropertyChanged(nameof(IsOpenPgp));
            OnPropertyChanged(nameof(IsSsh));
        }

        /// <summary>
        /// Handles the selected Saved Profile Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnSelectedSavedProfileChanged(string? value)
        {
            if (_suppressProfileSelection || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var profile = _store.Find(value);
            if (profile is not null)
            {
                ApplyProfile(profile);
                StatusText = "已载入节点“" + profile.NodeName + "”的本地配置（口令与私钥内容不会保存）。";
                ClearError();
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
        /// Handles the is Connected Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnIsConnectedChanged(bool value)
        {
            RefreshCommands();
        }

        /// <summary>
        /// Determines whether start Connection.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanStartConnection()
        {
            return !IsBusy;
        }

        /// <summary>
        /// Determines whether disconnect.
        /// </summary>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private bool CanDisconnect()
        {
            return !IsBusy && IsConnected;
        }

        /// <summary>
        /// Refreshes the commands.
        /// </summary>
        private void RefreshCommands()
        {
            ConnectCommand.NotifyCanExecuteChanged();
            TestConnectionCommand.NotifyCanExecuteChanged();
            DisconnectCommand.NotifyCanExecuteChanged();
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
            ConnectionStateText = IsConnected ? "已连接" : "未连接";
            ConnectedNodeName = IsConnected && !string.IsNullOrWhiteSpace(_connection.NodeName) ? _connection.NodeName : "—";
            ConnectedFingerprint = IsConnected && !string.IsNullOrWhiteSpace(_connection.Fingerprint)
                ? ShortenFingerprint(_connection.Fingerprint)
                : "—";
            ConnectedNodesText = _connection.ConnectedNodeNames.Count > 0
                ? string.Join(", ", _connection.ConnectedNodeNames)
                : "—";
        }

        /// <summary>
        /// Loads the saved Profiles.
        /// </summary>
        /// <param name="selectNodeName">The optional select Node Name.</param>
        private void LoadSavedProfiles(string? selectNodeName = null)
        {
            var document = _store.Load();
            _suppressProfileSelection = true;
            try
            {
                SavedProfiles.Clear();
                foreach (var profile in document.Profiles)
                {
                    SavedProfiles.Add(profile.NodeName);
                }

                var target = selectNodeName ?? document.LastNodeName;
                SelectedSavedProfile = target is not null && SavedProfiles.Contains(target) ? target : null;

                if (selectNodeName is null)
                {
                    var last = document.Profiles.FirstOrDefault(
                        profile => string.Equals(profile.NodeName, document.LastNodeName, StringComparison.Ordinal));
                    if (last is not null)
                    {
                        ApplyProfile(last);
                    }
                }
            }
            finally
            {
                _suppressProfileSelection = false;
            }
        }

        /// <summary>
        /// Applies the profile.
        /// </summary>
        /// <param name="profile">The profile.</param>
        private void ApplyProfile(ConnectionProfileModel profile)
        {
            NodeName = profile.NodeName;
            BaseUrl = string.IsNullOrWhiteSpace(profile.BaseUrl) ? ConnectionProfileModel.DefaultBaseUrl : profile.BaseUrl;
            UseSshTunnel = profile.UseSshTunnel;
            SshHost = profile.SshHost;
            SshUser = profile.SshUser;
            SshPortText = profile.SshPort.ToString(CultureInfo.InvariantCulture);
            RemotePortText = profile.RemotePort.ToString(CultureInfo.InvariantCulture);
            SshPrincipal = profile.SshPrincipal;
            SshPrivateKeyPath = profile.SshPrivateKeyPath;
            PinnedFingerprint = profile.PinnedPgpFingerprint;
            PinnedPublicKey = profile.PinnedPgpPublicKeyArmored;
            PinnedPublicKeyPath = string.Empty;
            AdminSecretKeyPath = profile.AdminSecretKeyPath;
            Passphrase = string.Empty;
            SelectedAuthMethod = AuthMethodOption.Find(profile.AuthenticationMethod);
        }

        /// <summary>
        /// Performs pick File Async.
        /// </summary>
        /// <param name="title">The title.</param>
        /// <param name="initialPath">The optional initial Path.</param>
        /// <returns>The resulting task&lt;string&gt;, or `null` when unavailable.</returns>
        private async Task<string?> PickFileAsync(string title, string? initialPath)
        {
            try
            {
                return await _dialogs.PickFileAsync(title, initialPath);
            }
            catch (Exception exception)
            {
                SetError("打开文件选择器失败：" + exception.Message);
                return null;
            }
        }

        /// <summary>
        /// Attempts to create Identity.
        /// </summary>
        /// <param name="profile">The profile.</param>
        /// <param name="identity">The optional identity.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
        private bool TryCreateIdentity(ConnectionProfileModel profile, out IClientIdentity? identity)
        {
            ClearError();
            if (ClientIdentityFactory.TryCreate(profile, Passphrase, out identity, out var error))
            {
                return true;
            }

            SetError(string.IsNullOrWhiteSpace(error) ? "无法创建客户端身份，请检查密钥配置。" : error);
            return false;
        }

        /// <summary>
        /// Attempts to parse Port.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="label">The label.</param>
        /// <param name="port">The port.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
        private bool TryParsePort(string text, string label, out int port)
        {
            if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port) &&
                port is > 0 and <= 65535)
            {
                return true;
            }

            SetError(label + "必须是 1-65535 之间的整数。");
            port = 0;
            return false;
        }

        /// <summary>
        /// Clears the passphrase.
        /// </summary>
        private void ClearPassphrase()
        {
            Passphrase = string.Empty;
        }

        /// <summary>
        /// Sets the error.
        /// </summary>
        /// <param name="message">The message.</param>
        private void SetError(string message)
        {
            ErrorText = message;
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
        /// Performs normalize Fingerprint.
        /// </summary>
        /// <param name="fingerprint">The fingerprint.</param>
        /// <returns>The string.</returns>
        private static string NormalizeFingerprint(string fingerprint)
        {
            return fingerprint
                .Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace(":", string.Empty, StringComparison.Ordinal)
                .Trim()
                .ToUpperInvariant();
        }

        /// <summary>
        /// Performs shorten Fingerprint.
        /// </summary>
        /// <param name="fingerprint">The fingerprint.</param>
        /// <returns>The string.</returns>
        private static string ShortenFingerprint(string fingerprint)
        {
            var normalized = NormalizeFingerprint(fingerprint);
            if (normalized.Length <= 16)
            {
                return normalized;
            }

            return normalized[..8] + "…" + normalized[^8..];
        }
    }
}
