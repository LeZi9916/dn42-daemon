using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Security.Pgp;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Frontend.ViewModels
{
    public enum NodeEditorMode
    {
        Create,
        Edit
    }

    /// <summary>
    /// Result of a successful <see cref="NodeEditorViewModel.TryBuild"/>. The caller applies it
    /// through <see cref="IProjectService.AddNode"/> or <see cref="IProjectService.UpdateNode"/>;
    /// the editor never writes to the project snapshot itself.
    /// </summary>
    public sealed class NodeEditorResult
    {
        public required NodeEditorMode Mode { get; init; }

        /// <summary>
        /// Name of the node that was loaded for editing (empty in create mode). Node names are
        /// immutable once created.
        /// </summary>
        public required string OriginalName { get; init; }

        public required NodeConfiguration Configuration { get; init; }

        /// <summary>
        /// Optional generated <c>node.id</c> content. <see cref="IProjectService.AddNode"/> and
        /// <see cref="IProjectService.UpdateNode"/> generate/refresh the block themselves; this is
        /// intended for previews.
        /// </summary>
        public string? IdentityBlockContent { get; init; }

        public IReadOnlyDictionary<string, string> Variables { get; init; } =
            new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public sealed class NodeEditorSaveRequestedEventArgs : EventArgs
    {
        public NodeEditorSaveRequestedEventArgs(NodeEditorResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            Result = result;
        }

        public NodeEditorResult Result { get; }
    }

    /// <summary>
    /// Preview text shown in the node editor tabs. The host supplies it through
    /// <see cref="NodeEditorViewModel.PreviewBuilder"/>; the editor falls back to
    /// <see cref="BirdPreviewBuilder"/> when a snapshot is attached.
    /// </summary>
    public sealed record NodeEditorPreviewContent(
        string PeerText,
        string BlocksText,
        string BirdConfText,
        string Status);

    public sealed partial class NodeVariableRowViewModel : ObservableObject
    {
        public NodeVariableRowViewModel(string name, string value, bool isBuiltIn)
        {
            _name = name;
            _value = value;
            IsBuiltIn = isBuiltIn;
        }

        [ObservableProperty]
        private string _name;

        [ObservableProperty]
        private string _value;

        public bool IsBuiltIn { get; }

        public bool IsEditable => !IsBuiltIn;

        public event EventHandler? RemoveRequested;

        [RelayCommand(CanExecute = nameof(CanRemove))]
        private void Remove()
        {
            RemoveRequested?.Invoke(this, EventArgs.Empty);
        }

        private bool CanRemove() => !IsBuiltIn;
    }

    public sealed partial class NodeEditorViewModel : ObservableObject
    {
        public const int MaxVariables = 64;

        public const int MaxVariableNameLength = BirdVariableRenderer.MaxNameLength;

        public const int MaxVariableValueLength = BirdVariableRenderer.MaxValueLength;

        private const int MaxServerNameLength = 253;

        private const string RouterIdOwnIp = "OWNIP";

        private static readonly string[] s_builtInVariableNames =
            [.. BirdVariableRenderer.BuiltInVariableNames];

        private AppSettings? _settings;
        private NodeConfiguration? _existingConfiguration;
        private string _originalName = string.Empty;
        private bool _isUpdatingPreview;
        private bool _isRefreshingBuiltIns;
        private Func<NodeEditorResult, NodeEditorPreviewContent>? _previewBuilder;

        public NodeEditorViewModel()
        {
            Variables.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasVariables));
        }

        public ObservableCollection<NodeVariableRowViewModel> Variables { get; } = [];

        private readonly IReadOnlyList<AuthMethodOption> _authenticationMethods = AuthMethodOption.All;

        public IReadOnlyList<AuthMethodOption> AuthenticationMethods => _authenticationMethods;

        /// <summary>
        /// Read-only project state used by the built-in <see cref="BirdPreviewBuilder"/> fallback.
        /// The host may assign it before <see cref="Load"/>; it is never mutated here. The Fleet
        /// page instead supplies <see cref="PreviewBuilder"/> and leaves this null.
        /// </summary>
        public ProjectSnapshot? Snapshot { get; set; }

        /// <summary>
        /// Host supplied preview builder. When set, the editor calls it with the validated
        /// <see cref="NodeEditorResult"/> and shows the returned tabs. Setting the property
        /// refreshes the preview immediately, which lets the host wire it after
        /// <see cref="Load"/>.
        /// </summary>
        public Func<NodeEditorResult, NodeEditorPreviewContent>? PreviewBuilder
        {
            get => _previewBuilder;
            set
            {
                if (ReferenceEquals(_previewBuilder, value))
                {
                    return;
                }

                _previewBuilder = value;
                RefreshPreview();
            }
        }

        /// <summary>
        /// Optional duplicate-name check supplied by the host (the editor has no snapshot).
        /// </summary>
        public Func<string, bool>? IsNodeNameTaken { get; set; }

        public event EventHandler<NodeEditorSaveRequestedEventArgs>? SaveRequested;

        public event EventHandler? CloseRequested;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Title))]
        [NotifyPropertyChangedFor(nameof(ModeLabel))]
        [NotifyPropertyChangedFor(nameof(IsNameEditable))]
        private NodeEditorMode _mode;

        [ObservableProperty]
        private string _nodeName = string.Empty;

        [ObservableProperty]
        private string _identitySourceLabel = "表单";

        [ObservableProperty]
        private string _ownIpv4 = string.Empty;

        [ObservableProperty]
        private string _ownIpv6 = string.Empty;

        [ObservableProperty]
        private bool _inetMember;

        [ObservableProperty]
        private string _inetOwnIpv4 = string.Empty;

        [ObservableProperty]
        private string _inetOwnIpv6 = string.Empty;

        [ObservableProperty]
        private string _internalAsn = string.Empty;

        [ObservableProperty]
        private string _nodeId = string.Empty;

        [ObservableProperty]
        private string _region = string.Empty;

        [ObservableProperty]
        private string _country = string.Empty;

        [ObservableProperty]
        private string _minBandwidth = string.Empty;

        [ObservableProperty]
        private string _routerId = RouterIdOwnIp;

        [ObservableProperty]
        private string _routeOriginLargeCommunity = "(4242423377, 1, NODE_ID)";

        [ObservableProperty]
        private string _routeRegionLargeCommunity = "(4242423377, 644, 145)";

        [ObservableProperty]
        private string _nodeOwnIpLargeCommunity = "(4242423377, 2, 1)";

        [ObservableProperty]
        private bool _hasConnection;

        [ObservableProperty]
        private bool _isConnectionImported;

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
        [NotifyPropertyChangedFor(nameof(IsOpenPgp))]
        [NotifyPropertyChangedFor(nameof(IsSsh))]
        private AuthMethodOption? _selectedAuthMethod;

        [ObservableProperty]
        private string _pinnedPgpFingerprint = string.Empty;

        [ObservableProperty]
        private string _pinnedPgpPublicKeyArmored = string.Empty;

        [ObservableProperty]
        private string _clientPgpSecretKeyPath = string.Empty;

        [ObservableProperty]
        private string _clientSshPrincipal = string.Empty;

        [ObservableProperty]
        private string _clientSshPrivateKeyPath = string.Empty;

        [ObservableProperty]
        private string _pgpSecretKeyHint = string.Empty;

        [ObservableProperty]
        private string _sshPrivateKeyHint = string.Empty;

        [ObservableProperty]
        private string _sshPrincipalHint = string.Empty;

        [ObservableProperty]
        private string _authenticationHint = string.Empty;

        [ObservableProperty]
        private string _statusMessage = "填写节点信息后点击“保存节点”。";

        [ObservableProperty]
        private IReadOnlyList<string> _errors = [];

        [ObservableProperty]
        private bool _hasErrors;

        [ObservableProperty]
        private string _errorText = string.Empty;

        [ObservableProperty]
        private string _peerPreviewText = "Peer 预览尚未生成。";

        [ObservableProperty]
        private string _blocksPreviewText = "Bird 配置块预览尚未生成。";

        [ObservableProperty]
        private string _birdConfPreviewText = "bird.conf 预览尚未生成。";

        [ObservableProperty]
        private string _previewStatus = "尚未生成预览";

        [ObservableProperty]
        private bool _isPreviewStale;

        public bool HasVariables => Variables.Count > 0;

        public bool IsOpenPgp => SelectedAuthMethod?.Method != AuthenticationMethod.Ssh;

        public bool IsSsh => SelectedAuthMethod?.Method == AuthenticationMethod.Ssh;

        public bool IsNameEditable => Mode == NodeEditorMode.Create;

        public string Title => Mode == NodeEditorMode.Create
            ? "新建节点"
            : string.IsNullOrEmpty(_originalName)
                ? "编辑节点"
                : "编辑节点 · " + _originalName;

        public string ModeLabel => Mode == NodeEditorMode.Create ? "新建节点" : "编辑节点";

        private readonly string _variablesHint =
            $"变量名需匹配 BIRD define 语法（字母或下划线开头，最长 {MaxVariableNameLength} 个字符），" +
            $"最多 {MaxVariables} 项；内置变量由身份字段自动生成且只读。";

        public string VariablesHint => _variablesHint;

        public void Load(
            NodeConfiguration? existing,
            NodeIdentity? identity,
            NodeConnectionSettings? connection,
            AppSettings settings,
            ProjectSnapshot? snapshot = null,
            ConnectionProfileModel? legacyConnection = null)
        {
            ArgumentNullException.ThrowIfNull(settings);

            _settings = settings;
            _existingConfiguration = existing;
            _originalName = existing?.Name ?? string.Empty;
            NodeName = existing?.Name ?? string.Empty;
            Snapshot = snapshot ?? Snapshot;
            Mode = existing is null ? NodeEditorMode.Create : NodeEditorMode.Edit;

            var resolvedIdentity = identity ?? existing?.Identity ?? new NodeIdentity();
            LoadIdentity(resolvedIdentity);
            LoadConnection(connection ?? existing?.Connection, legacyConnection, settings);
            LoadVariables(existing, resolvedIdentity);
            RefreshBuiltInVariables();
            RefreshHints();

            ClearValidationErrors();
            IsPreviewStale = false;
            StatusMessage = Mode == NodeEditorMode.Create
                ? "填写节点信息后点击“保存节点”。"
                : "修改后点击“保存节点”；接口与隧道配置保持不变。";
            RefreshPreview();
        }

        public bool TryBuild(
            [NotNullWhen(true)] out NodeEditorResult? result,
            out IReadOnlyList<string> errors)
        {
            var problems = new List<string>();
            var name = NodeName.Trim();

            if (!PathRules.IsValidNodeName(name))
            {
                problems.Add("节点名称无效：需以小写字母或数字开头，仅含小写字母、数字、点、下划线或连字符，最长 32 个字符。");
            }
            else
            {
                if (Mode == NodeEditorMode.Edit && !string.Equals(name, _originalName, StringComparison.Ordinal))
                {
                    problems.Add("编辑模式下不能修改节点名称。");
                }

                if (Mode == NodeEditorMode.Create && IsNodeNameTaken?.Invoke(name) == true)
                {
                    problems.Add($"节点名称“{name}”已存在。");
                }
            }

            var variables = BuildVariables(problems);
            var identity = BuildIdentity(problems, variables);
            var connection = HasConnection ? BuildConnection(problems) : null;

            if (problems.Count > 0)
            {
                SetValidationErrors(problems);
                StatusMessage = $"存在 {problems.Count} 个错误，修正后才能保存。";
                result = null;
                errors = problems;
                return false;
            }

            var interfaces = _existingConfiguration?.Interfaces is { } existingInterfaces
                ? new List<InterfaceDesired>(existingInterfaces)
                : new List<InterfaceDesired>();
            var tunnels = _existingConfiguration?.Tunnels is { } existingTunnels
                ? new List<TunnelDesired>(existingTunnels)
                : new List<TunnelDesired>();

            var configuration = new NodeConfiguration
            {
                SchemaVersion = SchemaVersions.Node,
                Name = name,
                Identity = identity,
                Connection = connection,
                Variables = new Dictionary<string, string>(variables, StringComparer.Ordinal),
                Interfaces = interfaces,
                Tunnels = tunnels
            };

            string? identityBlockContent = null;
            try
            {
                var existingIdentityContent = GetExistingIdentityBlockContent(name);
                identityBlockContent = existingIdentityContent is null
                    ? IdConfWriter.Create(identity, name)
                    : IdConfWriter.Update(existingIdentityContent, identity, name);
            }
            catch (Exception)
            {
                // Identity block content is optional for the editor result; the project service
                // reports the real error when it creates or updates the block.
            }

            result = new NodeEditorResult
            {
                Mode = Mode,
                OriginalName = _originalName,
                Configuration = configuration,
                IdentityBlockContent = identityBlockContent,
                Variables = new Dictionary<string, string>(variables, StringComparer.Ordinal)
            };
            errors = [];
            ClearValidationErrors();
            return true;
        }

        [RelayCommand]
        private void Save()
        {
            if (!TryBuild(out var result, out _) || result is null)
            {
                return;
            }

            StatusMessage = $"已生成节点“{result.Configuration.Name}”的配置，等待写入项目。";
            SaveRequested?.Invoke(this, new NodeEditorSaveRequestedEventArgs(result));
        }

        [RelayCommand]
        private void Cancel()
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        [RelayCommand]
        private void AddVariable()
        {
            if (Variables.Count(static row => !row.IsBuiltIn) >= MaxVariables)
            {
                StatusMessage = $"自定义变量不能超过 {MaxVariables} 项。";
                return;
            }

            var row = new NodeVariableRowViewModel(string.Empty, string.Empty, isBuiltIn: false);
            row.RemoveRequested += OnVariableRemoveRequested;
            row.PropertyChanged += OnVariableRowPropertyChanged;
            Variables.Add(row);
        }

        [RelayCommand]
        private void RefreshPreview()
        {
            _isUpdatingPreview = true;
            try
            {
                if (Mode == NodeEditorMode.Create && string.IsNullOrWhiteSpace(NodeName))
                {
                    ApplyPreview(new NodeEditorPreviewContent(
                        "—",
                        "填写节点信息后生成 Bird 配置块预览。",
                        "填写节点信息后生成 bird.conf 预览。",
                        "等待节点信息"));
                    IsPreviewStale = false;
                    return;
                }

                if (!TryBuild(out var result, out var problems) || result is null)
                {
                    var detail = problems.Count == 0 ? "表单尚未完成。" : problems[0];
                    ApplyPreview(new NodeEditorPreviewContent(
                        "—",
                        "—",
                        "—",
                        "预览不可用：" + detail));
                    IsPreviewStale = false;
                    return;
                }

                NodeEditorPreviewContent content;
                try
                {
                    content = PreviewBuilder is not null
                        ? PreviewBuilder(result)
                        : BuildFallbackPreview(result);
                }
                catch (Exception exception)
                {
                    content = new NodeEditorPreviewContent(
                        "—",
                        "—",
                        "—",
                        "预览生成失败：" + exception.Message);
                }

                ApplyPreview(content);
                IsPreviewStale = false;
            }
            finally
            {
                _isUpdatingPreview = false;
            }
        }

        private void ApplyPreview(NodeEditorPreviewContent content)
        {
            PeerPreviewText = content.PeerText;
            BlocksPreviewText = content.BlocksText;
            BirdConfPreviewText = content.BirdConfText;
            PreviewStatus = content.Status;
        }

        protected override void OnPropertyChanged(PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);

            if (e.PropertyName is nameof(PeerPreviewText)
                or nameof(BlocksPreviewText)
                or nameof(BirdConfPreviewText)
                or nameof(PreviewStatus)
                or nameof(IsPreviewStale)
                or nameof(Errors)
                or nameof(HasErrors)
                or nameof(ErrorText)
                or nameof(StatusMessage))
            {
                return;
            }

            if (IsIdentityProperty(e.PropertyName))
            {
                RefreshBuiltInVariables();
            }

            if (!_isUpdatingPreview)
            {
                IsPreviewStale = true;
            }
        }

        private static bool IsIdentityProperty(string? propertyName)
        {
            return propertyName is nameof(OwnIpv4)
                or nameof(OwnIpv6)
                or nameof(InetMember)
                or nameof(InetOwnIpv4)
                or nameof(InetOwnIpv6)
                or nameof(InternalAsn)
                or nameof(NodeId)
                or nameof(Region)
                or nameof(Country)
                or nameof(MinBandwidth)
                or nameof(RouterId)
                or nameof(RouteOriginLargeCommunity)
                or nameof(RouteRegionLargeCommunity)
                or nameof(NodeOwnIpLargeCommunity);
        }

        private void LoadIdentity(NodeIdentity identity)
        {
            var defaults = new NodeIdentity();
            OwnIpv4 = identity.OwnIpv4 ?? string.Empty;
            OwnIpv6 = identity.OwnIpv6 ?? string.Empty;
            InetMember = identity.Inet?.Member ?? false;
            InetOwnIpv4 = identity.Inet?.OwnIpv4 ?? string.Empty;
            InetOwnIpv6 = identity.Inet?.OwnIpv6 ?? string.Empty;
            InternalAsn = FormatNumber(identity.InternalAsn);
            NodeId = FormatNumber(identity.NodeId);
            Region = FormatNumber(identity.Region);
            Country = FormatNumber(identity.Country);
            MinBandwidth = FormatNumber(identity.MinBandwidth);
            RouterId = string.IsNullOrWhiteSpace(identity.RouterId) ? defaults.RouterId : identity.RouterId;
            RouteOriginLargeCommunity = string.IsNullOrWhiteSpace(identity.RouteOriginLargeCommunity)
                ? defaults.RouteOriginLargeCommunity
                : identity.RouteOriginLargeCommunity;
            RouteRegionLargeCommunity = string.IsNullOrWhiteSpace(identity.RouteRegionLargeCommunity)
                ? defaults.RouteRegionLargeCommunity
                : identity.RouteRegionLargeCommunity;
            NodeOwnIpLargeCommunity = string.IsNullOrWhiteSpace(identity.NodeOwnIpLargeCommunity)
                ? defaults.NodeOwnIpLargeCommunity
                : identity.NodeOwnIpLargeCommunity;
            IdentitySourceLabel = identity.Source == IdentitySource.File
                ? "id.conf（保存后转为表单）"
                : "表单";
        }

        private void LoadConnection(
            NodeConnectionSettings? connection,
            ConnectionProfileModel? legacyConnection,
            AppSettings settings)
        {
            IsConnectionImported = false;
            HasConnection = connection is not null;
            if (connection is null && legacyConnection is not null)
            {
                LoadLegacyConnection(legacyConnection);
                return;
            }

            if (connection is null)
            {
                BaseUrl = ConnectionProfileModel.DefaultBaseUrl;
                UseSshTunnel = false;
                SshHost = string.Empty;
                SshUser = string.Empty;
                SshPortText = ConnectionProfileModel.DefaultSshPort.ToString(CultureInfo.InvariantCulture);
                RemotePortText = ConnectionProfileModel.DefaultRemotePort.ToString(CultureInfo.InvariantCulture);
                SelectedAuthMethod = AuthMethodOption.Find(settings.DefaultAuthenticationMethod);
                PinnedPgpFingerprint = string.Empty;
                PinnedPgpPublicKeyArmored = string.Empty;
                ClientPgpSecretKeyPath = string.Empty;
                ClientSshPrincipal = string.Empty;
                ClientSshPrivateKeyPath = string.Empty;
                return;
            }

            BaseUrl = string.IsNullOrWhiteSpace(connection.BaseUrl)
                ? ConnectionProfileModel.DefaultBaseUrl
                : connection.BaseUrl;
            UseSshTunnel = connection.UseSshTunnel;
            SshHost = connection.SshHost ?? string.Empty;
            SshUser = connection.SshUser ?? string.Empty;
            SshPortText = connection.SshPort.ToString(CultureInfo.InvariantCulture);
            RemotePortText = connection.RemotePort.ToString(CultureInfo.InvariantCulture);
            SelectedAuthMethod = AuthMethodOption.Find(connection.AuthenticationMethod);
            PinnedPgpFingerprint = connection.PinnedPgpFingerprint ?? string.Empty;
            PinnedPgpPublicKeyArmored = connection.PinnedPgpPublicKeyArmored ?? string.Empty;
            ClientPgpSecretKeyPath = connection.ClientPgpSecretKeyPath ?? string.Empty;
            ClientSshPrincipal = connection.ClientSshPrincipal ?? string.Empty;
            ClientSshPrivateKeyPath = connection.ClientSshPrivateKeyPath ?? string.Empty;
        }

        private void LoadLegacyConnection(ConnectionProfileModel legacy)
        {
            HasConnection = true;
            IsConnectionImported = true;
            BaseUrl = string.IsNullOrWhiteSpace(legacy.BaseUrl)
                ? ConnectionProfileModel.DefaultBaseUrl
                : legacy.BaseUrl;
            UseSshTunnel = legacy.UseSshTunnel;
            SshHost = legacy.SshHost ?? string.Empty;
            SshUser = legacy.SshUser ?? string.Empty;
            SshPortText = (legacy.SshPort > 0 ? legacy.SshPort : ConnectionProfileModel.DefaultSshPort)
                .ToString(CultureInfo.InvariantCulture);
            RemotePortText = (legacy.RemotePort > 0 ? legacy.RemotePort : ConnectionProfileModel.DefaultRemotePort)
                .ToString(CultureInfo.InvariantCulture);
            SelectedAuthMethod = AuthMethodOption.Find(legacy.AuthenticationMethod);
            PinnedPgpFingerprint = legacy.PinnedPgpFingerprint ?? string.Empty;
            PinnedPgpPublicKeyArmored = legacy.PinnedPgpPublicKeyArmored ?? string.Empty;
            ClientPgpSecretKeyPath = legacy.AdminSecretKeyPath ?? string.Empty;
            ClientSshPrincipal = legacy.SshPrincipal ?? string.Empty;
            ClientSshPrivateKeyPath = legacy.SshPrivateKeyPath ?? string.Empty;
            RefreshHints();
        }

        private void LoadVariables(NodeConfiguration? existing, NodeIdentity identity)
        {
            foreach (var row in Variables)
            {
                row.RemoveRequested -= OnVariableRemoveRequested;
                row.PropertyChanged -= OnVariableRowPropertyChanged;
            }

            Variables.Clear();
            foreach (var name in s_builtInVariableNames)
            {
                Variables.Add(new NodeVariableRowViewModel(name, string.Empty, isBuiltIn: true));
            }

            var custom = new Dictionary<string, string>(StringComparer.Ordinal);
            AddCustomVariables(custom, existing?.Variables);
            AddCustomVariables(custom, identity.ExtraDefines);

            foreach (var pair in custom)
            {
                var row = new NodeVariableRowViewModel(pair.Key, pair.Value, isBuiltIn: false);
                row.RemoveRequested += OnVariableRemoveRequested;
                row.PropertyChanged += OnVariableRowPropertyChanged;
                Variables.Add(row);
            }
        }

        private static void AddCustomVariables(
            Dictionary<string, string> target,
            Dictionary<string, string>? source)
        {
            if (source is null)
            {
                return;
            }

            foreach (var pair in source)
            {
                if (s_builtInVariableNames.Contains(pair.Key, StringComparer.Ordinal) ||
                    target.ContainsKey(pair.Key))
                {
                    continue;
                }

                target[pair.Key] = pair.Value;
            }
        }

        private void RefreshBuiltInVariables()
        {
            if (_isRefreshingBuiltIns)
            {
                return;
            }

            _isRefreshingBuiltIns = true;
            try
            {
                foreach (var row in Variables)
                {
                    if (row.IsBuiltIn)
                    {
                        row.Value = GetBuiltInValue(row.Name);
                    }
                }
            }
            finally
            {
                _isRefreshingBuiltIns = false;
            }
        }

        private string GetBuiltInValue(string name)
        {
            return name switch
            {
                "OWNIP" => OwnIpv4.Trim(),
                "OWNIPv6" => OwnIpv6.Trim(),
                "INTAS" => InternalAsn.Trim(),
                "INET_OWNIP" => InetOwnIpv4.Trim(),
                "INET_OWNIPv6" => InetOwnIpv6.Trim(),
                "IS_INET_MEMBER" => InetMember ? "true" : "false",
                "NODE_NAME" => NodeName.Trim(),
                "ROUTER_ID" => RouterId.Trim(),
                "NODE_ID" => NodeId.Trim(),
                "NODE_REGION" => Region.Trim(),
                "NODE_COUNTRY" => Country.Trim(),
                "NODE_MIN_BANDWIDTH" => MinBandwidth.Trim(),
                "ROUTE_ORIGIN_LARGE_COMM" => RouteOriginLargeCommunity.Trim(),
                "ROUTE_REGION_LARGE_COMM" => RouteRegionLargeCommunity.Trim(),
                "NODE_OWN_IP_LARGE_COMM" => NodeOwnIpLargeCommunity.Trim(),
                _ => string.Empty
            };
        }

        private void RefreshHints()
        {
            var settings = _settings;
            PgpSecretKeyHint = BuildPathHint(
                settings?.DefaultPgpSecretKeyPath,
                "留空则继承全局设置中的 PGP 私钥路径。");
            SshPrivateKeyHint = BuildPathHint(
                settings?.DefaultSshPrivateKeyPath,
                "留空则继承全局设置中的 SSH 私钥路径。");
            SshPrincipalHint = BuildPathHint(
                settings?.DefaultSshPrincipal,
                "留空则继承全局设置中的 SSH principal。");
            var defaultMethod = AuthMethodOption.Find(
                settings?.DefaultAuthenticationMethod ?? AuthenticationMethod.OpenPgp);
            AuthenticationHint = "新建节点的默认认证方式：" + defaultMethod.Name + "。";
        }

        private static string BuildPathHint(string? value, string emptyHint)
        {
            return string.IsNullOrWhiteSpace(value) ? emptyHint : "留空则继承：" + value;
        }

        private Dictionary<string, string> BuildVariables(List<string> problems)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            var customCount = 0;
            foreach (var row in Variables)
            {
                if (row.IsBuiltIn)
                {
                    continue;
                }

                customCount++;
                if (customCount > MaxVariables)
                {
                    if (customCount == MaxVariables + 1)
                    {
                        problems.Add($"自定义变量不能超过 {MaxVariables} 项。");
                    }

                    continue;
                }

                var name = row.Name.Trim();
                var value = row.Value.Trim();
                if (name.Length == 0 && value.Length == 0)
                {
                    continue;
                }

                if (!VariableNameRegex().IsMatch(name))
                {
                    problems.Add(
                        $"变量名“{row.Name}”无效：需以字母或下划线开头，仅含字母、数字、下划线，最长 {MaxVariableNameLength} 个字符。");
                    continue;
                }

                if (s_builtInVariableNames.Contains(name, StringComparer.Ordinal))
                {
                    problems.Add($"变量“{name}”与内置变量重名，内置变量由身份字段自动生成。");
                    continue;
                }

                if (value.Length == 0)
                {
                    problems.Add($"变量“{name}”的值为空。");
                    continue;
                }

                if (value.Length > MaxVariableValueLength)
                {
                    problems.Add($"变量“{name}”的值过长（最多 {MaxVariableValueLength} 个字符）。");
                    continue;
                }

                if (value.Contains(';') || value.Contains('#') || value.Contains('\\') ||
                    value.Contains('"') || value.Contains('{') || value.Contains('}') ||
                    value.Contains('\n') || value.Contains('\r') || value.Contains('\0'))
                {
                    problems.Add($"变量“{name}”的值不能包含分号、井号、引号、花括号、反斜杠或换行。");
                    continue;
                }

                if (!result.TryAdd(name, value))
                {
                    problems.Add($"变量“{name}”重复。");
                }
            }

            return result;
        }

        private NodeIdentity BuildIdentity(
            List<string> problems,
            IReadOnlyDictionary<string, string> extraDefines)
        {
            var defaults = new NodeIdentity();

            var ownIpv4 = OwnIpv4.Trim();
            if (ownIpv4.Length == 0)
            {
                problems.Add("节点 IPv4（OWNIP）不能为空。");
            }
            else if (!IsIpv4(ownIpv4))
            {
                problems.Add("节点 IPv4（OWNIP）不是有效的 IPv4 地址。");
            }

            var ownIpv6 = OwnIpv6.Trim();
            if (ownIpv6.Length > 0 && !IsIpv6(ownIpv6))
            {
                problems.Add("节点 IPv6（OWNIPv6）不是有效的 IPv6 地址。");
            }

            var inetOwnIpv4 = InetOwnIpv4.Trim();
            if (inetOwnIpv4.Length > 0 && !IsIpv4(inetOwnIpv4))
            {
                problems.Add("INET IPv4 不是有效的 IPv4 地址。");
            }

            var inetOwnIpv6 = InetOwnIpv6.Trim();
            if (inetOwnIpv6.Length > 0 && !IsIpv6(inetOwnIpv6))
            {
                problems.Add("INET IPv6 不是有效的 IPv6 地址。");
            }

            var internalAsn = 0u;
            var asnText = InternalAsn.Trim();
            if (asnText.Length == 0)
            {
                problems.Add("内部 ASN（INTAS）不能为空。");
            }
            else if (!uint.TryParse(asnText, NumberStyles.Integer, CultureInfo.InvariantCulture, out internalAsn))
            {
                problems.Add("内部 ASN（INTAS）必须是 0-4294967295 之间的整数。");
            }
            else if (internalAsn == 0)
            {
                problems.Add("内部 ASN（INTAS）必须大于 0。");
            }

            var nodeId = ParseNonNegativeInt(NodeId, "节点 ID（NODE_ID）", problems);
            var region = ParseNonNegativeInt(Region, "节点区域（NODE_REGION）", problems);
            var country = ParseNonNegativeInt(Country, "节点国家（NODE_COUNTRY）", problems);
            var minBandwidth = ParseNonNegativeInt(MinBandwidth, "最小带宽（NODE_MIN_BANDWIDTH）", problems);

            var routerId = RouterId.Trim();
            if (routerId.Length == 0)
            {
                routerId = RouterIdOwnIp;
            }
            else if (!string.Equals(routerId, RouterIdOwnIp, StringComparison.Ordinal) && !IsIpv4(routerId))
            {
                problems.Add("Router ID 必须是 OWNIP 或点分 IPv4 地址。");
            }

            var routeOrigin = NormalizeCommunity(
                RouteOriginLargeCommunity,
                defaults.RouteOriginLargeCommunity,
                "路由起源 Large Community",
                problems);
            var routeRegion = NormalizeCommunity(
                RouteRegionLargeCommunity,
                defaults.RouteRegionLargeCommunity,
                "路由区域 Large Community",
                problems);
            var nodeOwnIp = NormalizeCommunity(
                NodeOwnIpLargeCommunity,
                defaults.NodeOwnIpLargeCommunity,
                "节点自身 IP Large Community",
                problems);

            return new NodeIdentity
            {
                Source = IdentitySource.Form,
                OwnIpv4 = ownIpv4,
                OwnIpv6 = ownIpv6,
                InternalAsn = internalAsn,
                Inet = new InetIdentity
                {
                    Member = InetMember,
                    OwnIpv4 = inetOwnIpv4,
                    OwnIpv6 = inetOwnIpv6
                },
                NodeId = nodeId,
                Region = region,
                Country = country,
                MinBandwidth = minBandwidth,
                RouteOriginLargeCommunity = routeOrigin,
                RouteRegionLargeCommunity = routeRegion,
                NodeOwnIpLargeCommunity = nodeOwnIp,
                ExtraDefines = new Dictionary<string, string>(extraDefines, StringComparer.Ordinal),
                RouterId = routerId
            };
        }

        private NodeConnectionSettings BuildConnection(List<string> problems)
        {
            var baseUrl = BaseUrl.Trim();
            if (UseSshTunnel)
            {
                // The daemon address is reached through the tunnel, so it is not required.
                if (baseUrl.Length == 0)
                {
                    baseUrl = ConnectionProfileModel.DefaultBaseUrl;
                }
            }
            else if (!IsValidBaseUrl(baseUrl))
            {
                problems.Add("节点地址格式无效：请输入类似 http://127.0.0.1:8787/ 的 http/https 绝对地址。");
            }

            var sshPort = ParsePort(SshPortText, "SSH 端口", problems);
            var remotePort = ParsePort(RemotePortText, "远程 daemon 端口", problems);

            var sshHost = SshHost.Trim();
            var sshUser = SshUser.Trim();
            if (UseSshTunnel)
            {
                if (sshHost.Length == 0)
                {
                    problems.Add("使用 SSH 隧道时必须填写 SSH 主机。");
                }
                else if (sshHost.Length > MaxServerNameLength ||
                         sshHost.Any(char.IsWhiteSpace) ||
                         sshHost.Contains(';') ||
                         sshHost.Contains('/'))
                {
                    problems.Add("SSH 主机格式无效。");
                }

                if (sshUser.Length == 0)
                {
                    problems.Add("使用 SSH 隧道时必须填写 SSH 用户名。");
                }
                else if (!SshUserRegex().IsMatch(sshUser))
                {
                    problems.Add("SSH 用户名格式无效：只允许字母、数字、_ . @ + -，最长 64 个字符。");
                }
            }

            var fingerprint = NormalizeFingerprint(PinnedPgpFingerprint);
            if (fingerprint.Length == 0)
            {
                problems.Add("固定 PGP 指纹不能为空：保存节点连接前必须固定 daemon 指纹。");
            }
            else if (!FingerprintRegex().IsMatch(fingerprint))
            {
                problems.Add("固定 PGP 指纹必须是 40 或 64 位十六进制字符（可含空格或冒号分隔）。");
            }

            var publicKey = PinnedPgpPublicKeyArmored.Trim();
            if (publicKey.Length > 0)
            {
                try
                {
                    var material = PgpPublicKeyMaterial.Import(publicKey);
                    var keyFingerprint = NormalizeFingerprint(material.Fingerprint);
                    if (fingerprint.Length > 0 && !string.Equals(keyFingerprint, fingerprint, StringComparison.Ordinal))
                    {
                        problems.Add($"固定 PGP 指纹与公钥不匹配：公钥指纹为 {keyFingerprint}。");
                    }
                }
                catch (Exception exception)
                {
                    problems.Add("PGP 公钥无法解析：" + exception.Message);
                }
            }

            var pgpSecretKeyPath = ClientPgpSecretKeyPath.Trim();
            ValidateOptionalPath(pgpSecretKeyPath, "节点 PGP 私钥路径", problems);
            var sshPrivateKeyPath = ClientSshPrivateKeyPath.Trim();
            ValidateOptionalPath(sshPrivateKeyPath, "节点 SSH 私钥路径", problems);

            var principal = ClientSshPrincipal.Trim();
            if (principal.Length > 0 && !SshPrincipalRegex().IsMatch(principal))
            {
                problems.Add("SSH principal 格式无效：只允许字母、数字、_ . @ + -，最长 128 个字符。");
            }

            var authMethod = SelectedAuthMethod?.Method ?? AuthenticationMethod.OpenPgp;
            if (authMethod == AuthenticationMethod.Ssh)
            {
                var resolvedPrincipal = principal.Length > 0
                    ? principal
                    : _settings?.DefaultSshPrincipal?.Trim() ?? string.Empty;
                if (resolvedPrincipal.Length == 0)
                {
                    problems.Add("SSH 认证需要 principal：节点字段与全局默认值均为空。");
                }
            }

            return new NodeConnectionSettings
            {
                BaseUrl = baseUrl,
                UseSshTunnel = UseSshTunnel,
                SshHost = sshHost,
                SshUser = sshUser,
                SshPort = sshPort,
                RemotePort = remotePort,
                AuthenticationMethod = authMethod,
                PinnedPgpFingerprint = fingerprint,
                PinnedPgpPublicKeyArmored = publicKey,
                ClientPgpSecretKeyPath = pgpSecretKeyPath,
                ClientSshPrincipal = principal,
                ClientSshPrivateKeyPath = sshPrivateKeyPath
            };
        }

        private static int ParseNonNegativeInt(string text, string label, List<string> problems)
        {
            var trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                return 0;
            }

            if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= 0)
            {
                return value;
            }

            problems.Add(label + "必须是非负整数。");
            return 0;
        }

        private static int ParsePort(string text, string label, List<string> problems)
        {
            if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) &&
                port is > 0 and <= 65535)
            {
                return port;
            }

            problems.Add(label + "必须是 1-65535 之间的整数。");
            return 0;
        }

        private static void ValidateOptionalPath(string path, string label, List<string> problems)
        {
            if (path.Length == 0)
            {
                return;
            }

            if (path.Length > 512)
            {
                problems.Add(label + "过长（最多 512 个字符）。");
                return;
            }

            if (path.Contains('\0'))
            {
                problems.Add(label + "包含无效字符。");
                return;
            }

            if (!Path.IsPathRooted(path))
            {
                problems.Add(label + "必须是绝对路径。");
            }
        }

        private static string NormalizeCommunity(
            string value,
            string fallback,
            string label,
            List<string> problems)
        {
            var trimmed = value.Trim();
            if (trimmed.Length == 0)
            {
                return fallback;
            }

            if (trimmed.Length > 128 ||
                trimmed.Contains(';') ||
                trimmed.Contains('#') ||
                trimmed.Contains('\\') ||
                trimmed.Contains('\n') ||
                trimmed.Contains('\r') ||
                trimmed.Contains('\0'))
            {
                problems.Add(label + "包含无效字符或过长。");
            }

            return trimmed;
        }

        private static bool IsValidBaseUrl(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var address))
            {
                return false;
            }

            return (address.Scheme == Uri.UriSchemeHttp || address.Scheme == Uri.UriSchemeHttps) &&
                   !string.IsNullOrWhiteSpace(address.Host) &&
                   string.IsNullOrEmpty(address.Query) &&
                   string.IsNullOrEmpty(address.Fragment) &&
                   string.IsNullOrEmpty(address.UserInfo);
        }

        private static bool IsIpv4(string value)
        {
            return IPAddress.TryParse(value, out var address) &&
                   address.AddressFamily == AddressFamily.InterNetwork;
        }

        private static bool IsIpv6(string value)
        {
            return IPAddress.TryParse(value, out var address) &&
                   address.AddressFamily == AddressFamily.InterNetworkV6;
        }

        private static string NormalizeFingerprint(string fingerprint)
        {
            return new string(
                    fingerprint
                        .Where(static character => !char.IsWhiteSpace(character) && character != ':')
                        .ToArray())
                .ToUpperInvariant();
        }

        private string? GetExistingIdentityBlockContent(string name)
        {
            if (Snapshot is null || !Snapshot.NodeBlocks.TryGetValue(name, out var blocks))
            {
                return null;
            }

            return blocks.Blocks.FirstOrDefault(
                static block => string.Equals(block.Id, "node.id", StringComparison.Ordinal))?.Content;
        }

        private NodeEditorPreviewContent BuildFallbackPreview(NodeEditorResult result)
        {
            var snapshot = Snapshot;
            if (snapshot is null)
            {
                return new NodeEditorPreviewContent(
                    "—",
                    "—",
                    "—",
                    "接入项目快照后才能生成预览。");
            }

            var name = result.Configuration.Name;
            var draftBlocks = new List<BirdPreviewBlock>();
            var identityContent = result.IdentityBlockContent;
            if (!string.IsNullOrEmpty(identityContent))
            {
                BirdBlockDefinition? existingIdentityBlock = null;
                if (snapshot.NodeBlocks.TryGetValue(name, out var nodeBlocks))
                {
                    existingIdentityBlock = nodeBlocks.Blocks.FirstOrDefault(
                        static block => string.Equals(block.Id, "node.id", StringComparison.Ordinal));
                }

                var identityChanged = existingIdentityBlock is null ||
                                      !string.Equals(
                                          existingIdentityBlock.Content,
                                          identityContent,
                                          StringComparison.Ordinal);
                if (identityChanged)
                {
                    draftBlocks.Add(new BirdPreviewBlock
                    {
                        Id = existingIdentityBlock?.Id ?? "node.id",
                        Scope = BirdBlockScope.Node,
                        Kind = BirdBlockKind.Defines,
                        Order = existingIdentityBlock?.Order ?? 0,
                        Enabled = existingIdentityBlock?.Enabled ?? true,
                        ReplacesGlobalBlockId = existingIdentityBlock?.ReplacesGlobalBlockId,
                        Content = identityContent
                    });
                }
            }

            var birdRoot = string.IsNullOrWhiteSpace(_settings?.BirdRoot)
                ? AppSettings.DefaultBirdRoot
                : _settings!.BirdRoot;
            var preview = BirdPreviewBuilder.Build(new BirdPreviewRequest
            {
                Snapshot = snapshot,
                NodeName = name,
                Node = result.Configuration,
                DraftBlocks = draftBlocks,
                BirdRoot = birdRoot
            });
            if (!preview.Success)
            {
                return new NodeEditorPreviewContent("—", "—", "—", preview.ErrorMessage);
            }

            var peerText = preview.Peers.Count == 0
                ? "没有解析到 BGP Peer。"
                : string.Join(Environment.NewLine, preview.Peers.Select(static peer =>
                    $"{peer.Name}  {peer.RemoteAddress}  AS{peer.RemoteAs}"));
            var blockText = string.Join(Environment.NewLine, preview.Blocks.Select(static block =>
                $"{block.Order:D3}  {(block.Scope == BirdBlockScope.Global ? "全局" : "节点")}  " +
                $"{block.Id}{(block.IsDraft ? "  [草稿]" : string.Empty)}"));
            return new NodeEditorPreviewContent(peerText, blockText, preview.BirdConf, preview.Summary);
        }

        private void OnVariableRemoveRequested(object? sender, EventArgs e)
        {
            if (sender is not NodeVariableRowViewModel row || row.IsBuiltIn)
            {
                return;
            }

            row.RemoveRequested -= OnVariableRemoveRequested;
            row.PropertyChanged -= OnVariableRowPropertyChanged;
            Variables.Remove(row);
        }

        private void OnVariableRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!_isUpdatingPreview &&
                e.PropertyName is nameof(NodeVariableRowViewModel.Name) or nameof(NodeVariableRowViewModel.Value))
            {
                IsPreviewStale = true;
            }
        }

        private void SetValidationErrors(List<string> problems)
        {
            Errors = problems;
            HasErrors = problems.Count > 0;
            ErrorText = string.Join(Environment.NewLine, problems);
        }

        private void ClearValidationErrors()
        {
            Errors = [];
            HasErrors = false;
            ErrorText = string.Empty;
        }

        private static string FormatNumber(uint value)
        {
            return value == 0 ? string.Empty : value.ToString(CultureInfo.InvariantCulture);
        }

        private static string FormatNumber(int value)
        {
            return value == 0 ? string.Empty : value.ToString(CultureInfo.InvariantCulture);
        }

        [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
        private static partial Regex VariableNameRegex();

        [GeneratedRegex("^(?:[0-9A-F]{40}|[0-9A-F]{64})$", RegexOptions.CultureInvariant)]
        private static partial Regex FingerprintRegex();

        [GeneratedRegex("^[A-Za-z0-9._@+-]{1,64}$", RegexOptions.CultureInvariant)]
        private static partial Regex SshUserRegex();

        [GeneratedRegex("^[A-Za-z0-9._@+-]{1,128}$", RegexOptions.CultureInvariant)]
        private static partial Regex SshPrincipalRegex();
    }
}
