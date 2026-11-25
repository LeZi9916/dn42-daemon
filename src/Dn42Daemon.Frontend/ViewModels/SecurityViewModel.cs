using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Security and diagnostics page: session identity (versions, pinned vs live fingerprint), trust
    /// entry management, <c>doctor</c>-style checks and the daemon's effective configuration.
    /// </summary>
    public sealed partial class SecurityViewModel : ObservableObject, IDisposable
    {
        private const int ProtocolVersionCurrent = ProtocolConstants.Version;

        private readonly IConnectionService _connection;
        private readonly IDialogService _dialogs;
        private bool _disposed;

        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private bool _isBusy;

        [ObservableProperty]
        private string _connectionSummary = "未连接 daemon";

        [ObservableProperty]
        private string _statusText = "连接 daemon 后可查看身份、信任库与诊断。";

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private bool _hasError;

        // Identity
        [ObservableProperty]
        private bool _hasIdentity;

        [ObservableProperty]
        private string _nodeNameText = "—";

        [ObservableProperty]
        private string _daemonVersionText = "—";

        [ObservableProperty]
        private string _apiVersionText = "—";

        [ObservableProperty]
        private string _protocolVersionText = "—";

        [ObservableProperty]
        private string _authMethodsText = "—";

        [ObservableProperty]
        private string _pinnedFingerprintText = "—";

        [ObservableProperty]
        private string _liveFingerprintText = "—";

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FingerprintStatusText))]
        private bool _fingerprintMatches;

        [ObservableProperty]
        private bool _protocolMismatch;

        [ObservableProperty]
        private string _compatibilityText = string.Empty;

        // Trust
        [ObservableProperty]
        private string _trustSummary = "尚未拉取信任条目。";

        [ObservableProperty]
        private string _trustVersionText = "—";

        [ObservableProperty]
        private TrustEntryRowViewModel? _selectedTrustEntry;

        [ObservableProperty]
        private TrustMethodOption _selectedTrustMethod = SecurityOptions.Methods[0];

        [ObservableProperty]
        private TrustRoleOption _selectedTrustRole = SecurityOptions.Roles[0];

        [ObservableProperty]
        private string _trustName = string.Empty;

        [ObservableProperty]
        private string _trustKeyContent = string.Empty;

        [ObservableProperty]
        private string _trustPrincipal = string.Empty;

        [ObservableProperty]
        private string _trustFormHint = "PGP：粘贴 armor 公钥（-----BEGIN PGP PUBLIC KEY BLOCK-----）。";

        [ObservableProperty]
        private bool _hasTrustEntries;

        // Diagnostics
        [ObservableProperty]
        private string _diagnosticsSummary = "尚未运行诊断。";

        [ObservableProperty]
        private string _diagnosticsTimestamp = "—";

        [ObservableProperty]
        private bool _hasDiagnostics;

        [ObservableProperty]
        private string _daemonConfigText = string.Empty;

        [ObservableProperty]
        private bool _hasDaemonConfig;

        public SecurityViewModel(IConnectionService connection, IDialogService dialogs)
        {
            ArgumentNullException.ThrowIfNull(connection);
            ArgumentNullException.ThrowIfNull(dialogs);

            _connection = connection;
            _dialogs = dialogs;
            _connection.ConnectionChanged += OnConnectionChanged;
            UpdateConnectionState();
        }

        public ObservableCollection<TrustEntryRowViewModel> TrustEntries { get; } = [];

        public ObservableCollection<DiagnosticRowViewModel> Diagnostics { get; } = [];

        public IReadOnlyList<TrustRoleOption> Roles { get; } = SecurityOptions.Roles;

        public IReadOnlyList<TrustMethodOption> Methods { get; } = SecurityOptions.Methods;

        public bool IsSshMethod => SelectedTrustMethod?.Method == AuthenticationMethod.Ssh;

        public string FingerprintStatusText => FingerprintMatches ? "指纹一致" : "指纹不一致";

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _connection.ConnectionChanged -= OnConnectionChanged;
        }

        [RelayCommand(CanExecute = nameof(CanRun))]
        private async Task RefreshAsync()
        {
            IsBusy = true;
            ClearError();
            StatusText = "正在读取身份与信任条目 ...";
            var errors = new List<string>();
            try
            {
                RefreshIdentity();
                await RefreshTrustAsync(errors);
                if (errors.Count == 0)
                {
                    StatusText = $"已刷新（{DateTime.Now:HH:mm:ss}）。";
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

        [RelayCommand(CanExecute = nameof(CanRun))]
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

        [RelayCommand(CanExecute = nameof(CanSubmitTrust))]
        private async Task AddTrustAsync()
        {
            var name = TrustName.Trim();
            var key = TrustKeyContent.Trim();
            if (name.Length == 0)
            {
                SetError("请填写信任条目名称。");
                return;
            }

            if (key.Length == 0)
            {
                SetError(IsSshMethod ? "请粘贴 SSH authorized key 行。" : "请粘贴 OpenPGP 公钥。");
                return;
            }

            var request = new TrustAddRequest
            {
                Method = IsSshMethod ? "ssh" : "pgp",
                Name = name,
                Role = SelectedTrustRole?.Role == TrustRole.ReadOnly ? "readOnly" : "admin",
                PublicKeyArmored = IsSshMethod ? null : key,
                SshPublicKey = IsSshMethod ? key : null,
                Principal = IsSshMethod ? TrustPrincipal.Trim() : null
            };

            var confirmed = await _dialogs.ConfirmAsync(
                "修改信任库",
                $"将添加信任条目“{name}”（{SelectedTrustRole?.Label ?? "Admin"}）。\n\n" +
                "修改信任库会使其他已建立的会话失效，需要它们重新连接；当前会话会保持可用。",
                "添加",
                "取消");
            if (!confirmed)
            {
                return;
            }

            IsBusy = true;
            ClearError();
            StatusText = "正在添加信任条目 ...";
            try
            {
                var response = await _connection.AddTrustEntryAsync(request, CancellationToken.None);
                if (!response.Success)
                {
                    SetError("添加信任条目失败：" + DescribeTrustFailure(response.Failure));
                    StatusText = "添加失败。";
                    return;
                }

                TrustName = string.Empty;
                TrustKeyContent = string.Empty;
                TrustPrincipal = string.Empty;
                StatusText = "已添加信任条目：" + (response.Entry?.Identity ?? name);
                await RefreshTrustAsync([]);
            }
            catch (Exception exception)
            {
                SetError("添加信任条目失败：" + ConnectionErrors.Describe(exception));
                StatusText = "添加失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        [RelayCommand(CanExecute = nameof(CanRemoveTrust))]
        private async Task RemoveTrustAsync()
        {
            var entry = SelectedTrustEntry;
            if (entry is null)
            {
                return;
            }

            var confirmed = await _dialogs.ConfirmAsync(
                "删除信任条目",
                $"将删除信任条目“{entry.Name}”（{entry.Identity}）。\n\n" +
                "该身份之后无法建立会话；其他已建立的会话会立即失效。",
                "删除",
                "取消");
            if (!confirmed)
            {
                return;
            }

            IsBusy = true;
            ClearError();
            StatusText = "正在删除信任条目 ...";
            try
            {
                var response = await _connection.RemoveTrustEntryAsync(
                    entry.Identity,
                    entry.Entry.Method,
                    CancellationToken.None);
                if (!response.Success)
                {
                    SetError("删除信任条目失败：" + DescribeTrustFailure(response.Failure));
                    StatusText = "删除失败。";
                    return;
                }

                StatusText = "已删除信任条目：" + entry.Identity;
                await RefreshTrustAsync([]);
            }
            catch (Exception exception)
            {
                SetError("删除信任条目失败：" + ConnectionErrors.Describe(exception));
                StatusText = "删除失败。";
            }
            finally
            {
                IsBusy = false;
                RefreshCommands();
            }
        }

        partial void OnSelectedTrustMethodChanged(TrustMethodOption value)
        {
            OnPropertyChanged(nameof(IsSshMethod));
            TrustFormHint = IsSshMethod
                ? "SSH：粘贴 authorized_keys 行（ssh-ed25519 AAAA... comment），并填写 principal。"
                : "PGP：粘贴 armor 公钥（-----BEGIN PGP PUBLIC KEY BLOCK-----）。";
            RefreshCommands();
        }

        partial void OnSelectedTrustEntryChanged(TrustEntryRowViewModel? value)
        {
            RefreshCommands();
        }

        partial void OnTrustNameChanged(string value)
        {
            RefreshCommands();
        }

        partial void OnTrustKeyContentChanged(string value)
        {
            RefreshCommands();
        }

        partial void OnTrustPrincipalChanged(string value)
        {
            RefreshCommands();
        }

        partial void OnIsConnectedChanged(bool value)
        {
            RefreshCommands();
        }

        partial void OnIsBusyChanged(bool value)
        {
            RefreshCommands();
        }

        private bool CanRun()
        {
            return IsConnected && !IsBusy;
        }

        private bool CanSubmitTrust()
        {
            return IsConnected &&
                   !IsBusy &&
                   !string.IsNullOrWhiteSpace(TrustName) &&
                   !string.IsNullOrWhiteSpace(TrustKeyContent);
        }

        private bool CanRemoveTrust()
        {
            return IsConnected && !IsBusy && SelectedTrustEntry is not null;
        }

        private void RefreshCommands()
        {
            RefreshCommand.NotifyCanExecuteChanged();
            RunDiagnosticsCommand.NotifyCanExecuteChanged();
            AddTrustCommand.NotifyCanExecuteChanged();
            RemoveTrustCommand.NotifyCanExecuteChanged();
        }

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
                AuthMethodsText = "—";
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
            ApiVersionText = string.IsNullOrWhiteSpace(identity.ApiVersion) ? "—" : identity.ApiVersion;
            ProtocolVersionText = identity.ProtocolVersion.ToString(CultureInfo.InvariantCulture);
            AuthMethodsText = identity.AuthMethods.Count == 0
                ? "—"
                : string.Join(" · ", identity.AuthMethods.Select(static method => method == AuthenticationMethod.Ssh ? "SSH" : "OpenPGP"));

            var pinned = NormalizeFingerprint(_connection.ActiveProfile?.PinnedPgpFingerprint);
            var live = NormalizeFingerprint(identity.PgpFingerprint);
            PinnedFingerprintText = string.IsNullOrWhiteSpace(pinned) ? "—" : ShortenFingerprint(pinned);
            LiveFingerprintText = string.IsNullOrWhiteSpace(live) ? "—" : ShortenFingerprint(live);
            FingerprintMatches = pinned.Length > 0 && string.Equals(pinned, live, StringComparison.OrdinalIgnoreCase);
            OnPropertyChanged(nameof(FingerprintStatusText));

            ProtocolMismatch = identity.ProtocolVersion != ProtocolVersionCurrent;
            if (ProtocolMismatch)
            {
                CompatibilityText =
                    $"daemon 协议版本 {identity.ProtocolVersion.ToString(CultureInfo.InvariantCulture)} 与客户端（{ProtocolVersionCurrent.ToString(CultureInfo.InvariantCulture)}）不一致，请升级较旧的一侧。";
            }
            else if (!string.Equals(identity.ApiVersion, ProtocolConstants.ApiVersion, StringComparison.Ordinal))
            {
                CompatibilityText = "daemon API 版本与客户端不一致：" + identity.ApiVersion;
            }
            else
            {
                CompatibilityText = "协议与 API 版本一致。";
            }
        }

        private async Task RefreshTrustAsync(List<string> errors)
        {
            try
            {
                var entries = await _connection.GetTrustEntriesAsync(CancellationToken.None);
                TrustEntries.Clear();
                foreach (var entry in entries
                             .OrderByDescending(static entry => entry.Role == TrustRole.Admin)
                             .ThenBy(static entry => entry.Name, StringComparer.Ordinal))
                {
                    TrustEntries.Add(new TrustEntryRowViewModel(entry));
                }

                HasTrustEntries = TrustEntries.Count > 0;
                var admins = TrustEntries.Count(static row => row.IsAdmin);
                TrustSummary = TrustEntries.Count == 0
                    ? "信任库为空。"
                    : $"{TrustEntries.Count.ToString(CultureInfo.InvariantCulture)} 条 · 管理员 {admins.ToString(CultureInfo.InvariantCulture)} 条";
                SelectedTrustEntry ??= TrustEntries.FirstOrDefault();
            }
            catch (Exception exception)
            {
                errors.Add("信任库：" + ConnectionErrors.Describe(exception));
                TrustSummary = "信任库不可用：" + ConnectionErrors.Describe(exception);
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
            RefreshIdentity();
            if (!IsConnected)
            {
                TrustEntries.Clear();
                HasTrustEntries = false;
                Diagnostics.Clear();
                HasDiagnostics = false;
                DaemonConfigText = string.Empty;
                HasDaemonConfig = false;
                StatusText = "连接已断开，无法读取身份与诊断。";
            }

            RefreshCommands();
        }

        private static string DescribeTrustFailure(string? failure)
        {
            return failure switch
            {
                null or "" => "未知原因",
                "name_required" => "名称为空",
                "name_too_long" => "名称过长（最多 64 字符）",
                "invalid_method" => "认证类型无效",
                "public_key_required" or "ssh_key_required" => "缺少公钥",
                "invalid_public_key" => "公钥无法解析",
                "invalid_principal" => "principal 含非法字符",
                "principal_required" => "SSH 条目需要 principal",
                "gpg_unavailable" => "节点上没有可用的 gpg，无法导入 PGP 公钥",
                "FingerprintMismatch" => "公钥指纹与给定指纹不一致",
                "DuplicateEntry" => "该身份已存在",
                "InvalidEntry" => "条目内容无效",
                "KeyMissing" => "缺少公钥内容",
                "NotFound" => "条目不存在",
                _ => failure
            };
        }

        private static string NormalizeFingerprint(string? value)
        {
            return string.IsNullOrWhiteSpace(value)
                ? string.Empty
                : value.Replace(" ", string.Empty, StringComparison.Ordinal)
                    .Replace(":", string.Empty, StringComparison.Ordinal)
                    .ToUpperInvariant();
        }

        private static string ShortenFingerprint(string value)
        {
            return value.Length <= 16 ? value : value[..8] + "…" + value[^8..];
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
    }
}
