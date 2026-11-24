using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Security.Pgp;
using Dn42Daemon.Security.Processes;
using Dn42Daemon.Security.Ssh;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed partial class ConnectionViewModel : ObservableObject, IDisposable
    {
        private readonly IConnectionService _connection;
        private readonly IDialogService _dialogs;
        private readonly ConnectionProfileStore _store;
        private readonly IReadOnlyList<AuthMethodOption> _authMethods = AuthMethodOption.All;
        private bool _suppressProfileSelection;
        private bool _disposed;

        [ObservableProperty]
        private string _nodeName = string.Empty;

        [ObservableProperty]
        private string _baseUrl = ConnectionProfileModel.DefaultBaseUrl;

        [ObservableProperty]
        private bool _useSshTunnel;

        [ObservableProperty]
        private string _sshHost = string.Empty;

        [ObservableProperty]
        private string _sshUser = string.Empty;

        [ObservableProperty]
        private string _sshPortText = ConnectionProfileModel.DefaultSshPort.ToString(CultureInfo.InvariantCulture);

        [ObservableProperty]
        private string _remotePortText = ConnectionProfileModel.DefaultRemotePort.ToString(CultureInfo.InvariantCulture);

        [ObservableProperty]
        private string _sshPrincipal = string.Empty;

        [ObservableProperty]
        private string _sshPrivateKeyPath = string.Empty;

        [ObservableProperty]
        private string _pinnedFingerprint = string.Empty;

        [ObservableProperty]
        private string _pinnedPublicKey = string.Empty;

        [ObservableProperty]
        private string _pinnedPublicKeyPath = string.Empty;

        [ObservableProperty]
        private string _adminSecretKeyPath = string.Empty;

        [ObservableProperty]
        private string _passphrase = string.Empty;

        [ObservableProperty]
        private AuthMethodOption? _selectedAuthMethod;

        [ObservableProperty]
        private string? _selectedSavedProfile;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private string _connectionStateText = "未连接";

        [ObservableProperty]
        private string _connectedNodeName = "—";

        [ObservableProperty]
        private string _connectedFingerprint = "—";

        [ObservableProperty]
        private string _connectedNodesText = "—";

        [ObservableProperty]
        private string _statusText = "尚未连接 daemon。连接成功后配置会保存在本机（不含口令与私钥内容）。";

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private bool _hasError;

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

        public ObservableCollection<string> SavedProfiles { get; } = [];

        public IReadOnlyList<AuthMethodOption> AuthMethods => _authMethods;

        public string StorePath => _store.StorePath;

        public bool IsOpenPgp => SelectedAuthMethod?.Method != AuthenticationMethod.Ssh;

        public bool IsSsh => SelectedAuthMethod?.Method == AuthenticationMethod.Ssh;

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

        partial void OnSelectedAuthMethodChanged(AuthMethodOption? value)
        {
            OnPropertyChanged(nameof(IsOpenPgp));
            OnPropertyChanged(nameof(IsSsh));
        }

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

        partial void OnIsBusyChanged(bool value)
        {
            RefreshCommands();
        }

        partial void OnIsConnectedChanged(bool value)
        {
            RefreshCommands();
        }

        private bool CanStartConnection()
        {
            return !IsBusy;
        }

        private bool CanDisconnect()
        {
            return !IsBusy && IsConnected;
        }

        private void RefreshCommands()
        {
            ConnectCommand.NotifyCanExecuteChanged();
            TestConnectionCommand.NotifyCanExecuteChanged();
            DisconnectCommand.NotifyCanExecuteChanged();
        }

        private void OnConnectionChanged(object? sender, EventArgs e)
        {
            UpdateConnectionState();
        }

        private void UpdateConnectionState()
        {
            IsConnected = _connection.IsConnected;
            ConnectionStateText = IsConnected ? "已连接" : "未连接";
            ConnectedNodeName = IsConnected && !string.IsNullOrWhiteSpace(_connection.NodeName) ? _connection.NodeName : "—";
            ConnectedFingerprint = IsConnected && !string.IsNullOrWhiteSpace(_connection.Fingerprint)
                ? ShortenFingerprint(_connection.Fingerprint)
                : "—";
            ConnectedNodesText = _connection is IMultiNodeConnection multi && multi.ConnectedNodeNames.Count > 0
                ? string.Join(", ", multi.ConnectedNodeNames)
                : "—";
        }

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

        private bool TryCreateIdentity(ConnectionProfileModel profile, out IClientIdentity? identity)
        {
            identity = null;
            ClearError();

            if (profile.AuthenticationMethod == AuthenticationMethod.Ssh)
            {
                identity = new SshClientIdentity(
                    new SshKeygenService(new ExternalProcessRunner()),
                    profile.SshPrincipal,
                    profile.SshPrivateKeyPath);
                return true;
            }

            try
            {
                var armored = File.ReadAllText(profile.AdminSecretKeyPath);
                identity = OpenPgpClientIdentity.Import(armored, Passphrase);
                return true;
            }
            catch (Exception exception)
            {
                SetError(ConnectionErrors.Describe(exception));
                return false;
            }
        }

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

        private void ClearPassphrase()
        {
            Passphrase = string.Empty;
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

        private static string NormalizeFingerprint(string fingerprint)
        {
            return fingerprint
                .Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace(":", string.Empty, StringComparison.Ordinal)
                .Trim()
                .ToUpperInvariant();
        }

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
