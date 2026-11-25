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
using System.Text.RegularExpressions;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Defines the supported node Editor Mode values.
    /// </summary>
    public enum NodeEditorMode
    {
        /// <summary>
        /// Represents the create value.
        /// </summary>
        Create,
        /// <summary>
        /// Represents the edit value.
        /// </summary>
        Edit
    }

    /// <summary>
    /// Result of a successful <see cref="NodeEditorViewModel.TryBuild"/>. The caller applies it
    /// through <see cref="IProjectService.AddNode"/> or <see cref="IProjectService.UpdateNode"/>;
    /// the editor never writes to the project snapshot itself.
    /// </summary>
    public sealed class NodeEditorResult
    {
        /// <summary>
        /// Gets or sets the mode.
        /// </summary>
        public required NodeEditorMode Mode { get; init; }

        /// <summary>
        /// Name of the node that was loaded for editing (empty in create mode). Node names are
        /// immutable once created.
        /// </summary>
        public required string OriginalName { get; init; }

        /// <summary>
        /// Gets or sets the configuration.
        /// </summary>
        public required NodeConfiguration Configuration { get; init; }

        /// <summary>
        /// Optional generated <c>node.id</c> content. <see cref="IProjectService.AddNode"/> and
        /// <see cref="IProjectService.UpdateNode"/> generate/refresh the block themselves; this is
        /// intended for previews.
        /// </summary>
        public string? IdentityBlockContent { get; init; }

        /// <summary>
        /// Gets or sets the variables.
        /// </summary>
        public IReadOnlyDictionary<string, string> Variables { get; init; } =
            new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// Represents node Editor Save Requested Event Args.
    /// </summary>
    public sealed class NodeEditorSaveRequestedEventArgs : EventArgs
    {
        /// <summary>
        /// Initializes a new instance of the NodeEditorSaveRequestedEventArgs class.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public NodeEditorSaveRequestedEventArgs(NodeEditorResult result)
        {
            ArgumentNullException.ThrowIfNull(result);
            Result = result;
        }

        /// <summary>
        /// Gets or sets the result.
        /// </summary>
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

    /// <summary>
    /// Node editor form. It owns the node name, the daemon connection settings and the custom node
    /// variables; the node identity (OWNIP, INTAS, ...) is edited on the node variables page and is
    /// only carried through unchanged so saving the form never rewrites the identity.
    /// </summary>
    public sealed partial class NodeEditorViewModel : ObservableObject
    {
        /// <summary>
        /// Defines the max Variables constant.
        /// </summary>
        public const int MaxVariables = 64;

        /// <summary>
        /// Defines the max Variable Name Length constant.
        /// </summary>
        public const int MaxVariableNameLength = BirdVariableRenderer.MaxNameLength;

        /// <summary>
        /// Defines the max Variable Value Length constant.
        /// </summary>
        public const int MaxVariableValueLength = BirdVariableRenderer.MaxValueLength;

        /// <summary>
        /// Defines the max Server Name Length constant.
        /// </summary>
        private const int MaxServerNameLength = 253;

        /// <summary>
        /// Shared static state for built In Variable Names.
        /// </summary>
        private static readonly string[] s_builtInVariableNames =
            [.. BirdVariableRenderer.BuiltInVariableNames];

        /// <summary>
        /// Backing field that stores the settings.
        /// </summary>
        private AppSettings? _settings;
        /// <summary>
        /// Backing field that stores the existing Configuration.
        /// </summary>
        private NodeConfiguration? _existingConfiguration;
        /// <summary>
        /// Backing field that stores the identity.
        /// </summary>
        private NodeIdentity _identity = new() { Source = IdentitySource.Form };
        /// <summary>
        /// Backing field that stores the original Name.
        /// </summary>
        private string _originalName = string.Empty;
        /// <summary>
        /// Backing field that stores the is Updating Preview.
        /// </summary>
        private bool _isUpdatingPreview;
        /// <summary>
        /// Backing field that stores the preview Builder.
        /// </summary>
        private Func<NodeEditorResult, NodeEditorPreviewContent>? _previewBuilder;

        /// <summary>
        /// Initializes a new instance of the NodeEditorViewModel class.
        /// </summary>
        public NodeEditorViewModel()
        {
            Variables.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasVariables));
        }

        /// <summary>
        /// Gets or sets the variables.
        /// </summary>
        public ObservableCollection<NodeVariableRowViewModel> Variables { get; } = [];

        /// <summary>
        /// Backing field that stores the authentication Methods.
        /// </summary>
        private readonly IReadOnlyList<AuthMethodOption> _authenticationMethods = AuthMethodOption.All;

        /// <summary>
        /// Backing field that stores the connection Modes.
        /// </summary>
        private readonly IReadOnlyList<ConnectionModeOption> _connectionModes = ConnectionModeOption.All;

        /// <summary>
        /// Gets or sets the authentication Methods.
        /// </summary>
        public IReadOnlyList<AuthMethodOption> AuthenticationMethods => _authenticationMethods;

        /// <summary>
        /// Gets the transports offered by the "连接方式" selector.
        /// </summary>
        public IReadOnlyList<ConnectionModeOption> ConnectionModes => _connectionModes;

        /// <summary>
        /// Selected transport. Kept in sync with <see cref="UseSshTunnel"/>, which stays the field
        /// that is persisted, so both the selector and the tunnel-only blocks follow one source of
        /// truth.
        /// </summary>
        public ConnectionModeOption SelectedConnectionMode
        {
            get => ConnectionModeOption.Find(UseSshTunnel);
            set
            {
                if (value is not null)
                {
                    UseSshTunnel = value.UseSshTunnel;
                }
            }
        }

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

        /// <summary>
        /// Raised when save Requested occurs.
        /// </summary>
        public event EventHandler<NodeEditorSaveRequestedEventArgs>? SaveRequested;

        /// <summary>
        /// Raised when close Requested occurs.
        /// </summary>
        public event EventHandler? CloseRequested;

        /// <summary>
        /// Backing field for the mode observable property.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(Title))]
        [NotifyPropertyChangedFor(nameof(ModeLabel))]
        [NotifyPropertyChangedFor(nameof(IsNameEditable))]
        private NodeEditorMode _mode;

        /// <summary>
        /// Backing field for the node Name observable property.
        /// </summary>
        [ObservableProperty]
        private string _nodeName = string.Empty;

        /// <summary>
        /// Backing field for the is Connection Imported observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isConnectionImported;

        /// <summary>
        /// Backing field for the base Url observable property.
        /// </summary>
        [ObservableProperty]
        private string _baseUrl = ConnectionProfileModel.DefaultBaseUrl;

        /// <summary>
        /// Backing field for the use Ssh Tunnel observable property.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SelectedConnectionMode))]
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
        /// Backing field for the selected Auth Method observable property.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsOpenPgp))]
        [NotifyPropertyChangedFor(nameof(IsSsh))]
        private AuthMethodOption? _selectedAuthMethod;

        /// <summary>
        /// Backing field for the pinned Pgp Fingerprint observable property.
        /// </summary>
        [ObservableProperty]
        private string _pinnedPgpFingerprint = string.Empty;

        /// <summary>
        /// Backing field for the pinned Pgp Public Key Armored observable property.
        /// </summary>
        [ObservableProperty]
        private string _pinnedPgpPublicKeyArmored = string.Empty;

        /// <summary>
        /// Backing field for the client Pgp Secret Key Path observable property.
        /// </summary>
        [ObservableProperty]
        private string _clientPgpSecretKeyPath = string.Empty;

        /// <summary>
        /// Backing field for the client Ssh Principal observable property.
        /// </summary>
        [ObservableProperty]
        private string _clientSshPrincipal = string.Empty;

        /// <summary>
        /// Backing field for the client Ssh Private Key Path observable property.
        /// </summary>
        [ObservableProperty]
        private string _clientSshPrivateKeyPath = string.Empty;

        /// <summary>
        /// Backing field for the pgp Secret Key Hint observable property.
        /// </summary>
        [ObservableProperty]
        private string _pgpSecretKeyHint = string.Empty;

        /// <summary>
        /// Backing field for the ssh Private Key Hint observable property.
        /// </summary>
        [ObservableProperty]
        private string _sshPrivateKeyHint = string.Empty;

        /// <summary>
        /// Backing field for the ssh Principal Hint observable property.
        /// </summary>
        [ObservableProperty]
        private string _sshPrincipalHint = string.Empty;

        /// <summary>
        /// Backing field for the authentication Hint observable property.
        /// </summary>
        [ObservableProperty]
        private string _authenticationHint = string.Empty;

        /// <summary>
        /// Backing field for the status Message observable property.
        /// </summary>
        [ObservableProperty]
        private string _statusMessage = "填写节点信息后点击“保存节点”。";

        /// <summary>
        /// Backing field for the errors observable property.
        /// </summary>
        [ObservableProperty]
        private IReadOnlyList<string> _errors = [];

        /// <summary>
        /// Backing field for the has Errors observable property.
        /// </summary>
        [ObservableProperty]
        private bool _hasErrors;

        /// <summary>
        /// Backing field for the error Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _errorText = string.Empty;

        /// <summary>
        /// Backing field for the peer Preview Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _peerPreviewText = "Peer 预览尚未生成。";

        /// <summary>
        /// Backing field for the blocks Preview Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _blocksPreviewText = "Bird 配置块预览尚未生成。";

        /// <summary>
        /// Backing field for the bird Conf Preview Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _birdConfPreviewText = "bird.conf 预览尚未生成。";

        /// <summary>
        /// Backing field for the preview Status observable property.
        /// </summary>
        [ObservableProperty]
        private string _previewStatus = "尚未生成预览";

        /// <summary>
        /// Backing field for the is Preview Stale observable property.
        /// </summary>
        [ObservableProperty]
        private bool _isPreviewStale;

        /// <summary>
        /// Gets a value indicating whether variables is available.
        /// </summary>
        public bool HasVariables => Variables.Count > 0;

        /// <summary>
        /// Gets a value indicating whether open Pgp is active.
        /// </summary>
        public bool IsOpenPgp => SelectedAuthMethod?.Method != AuthenticationMethod.Ssh;

        /// <summary>
        /// Gets a value indicating whether ssh is active.
        /// </summary>
        public bool IsSsh => SelectedAuthMethod?.Method == AuthenticationMethod.Ssh;

        /// <summary>
        /// Gets a value indicating whether name Editable is active.
        /// </summary>
        public bool IsNameEditable => Mode == NodeEditorMode.Create;

        /// <summary>
        /// Gets or sets the title.
        /// </summary>
        public string Title => Mode == NodeEditorMode.Create
            ? "新建节点"
            : string.IsNullOrEmpty(_originalName)
                ? "编辑节点"
                : "编辑节点 · " + _originalName;

        /// <summary>
        /// Gets or sets the mode Label.
        /// </summary>
        public string ModeLabel => Mode == NodeEditorMode.Create ? "新建节点" : "编辑节点";

        /// <summary>
        /// Backing field that stores the variables Hint.
        /// </summary>
        private readonly string _variablesHint =
            $"变量名需匹配 BIRD define 语法（字母或下划线开头，最长 {MaxVariableNameLength} 个字符），" +
            $"最多 {MaxVariables} 项；节点身份（OWNIP、INTAS 等）在“节点变量”页维护。";

        /// <summary>
        /// Gets or sets the variables Hint.
        /// </summary>
        public string VariablesHint => _variablesHint;

        /// <summary>
        /// Loads the the value.
        /// </summary>
        /// <param name="existing">The optional existing.</param>
        /// <param name="identity">The optional identity.</param>
        /// <param name="connection">The optional connection.</param>
        /// <param name="settings">The settings.</param>
        /// <param name="snapshot">The optional snapshot.</param>
        /// <param name="legacyConnection">The optional legacy Connection.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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
            _identity = identity
                ?? existing?.Identity
                ?? new NodeIdentity { Source = IdentitySource.Form };

            LoadConnection(connection ?? existing?.Connection, legacyConnection, settings);
            LoadVariables(existing?.Variables, _identity);
            RefreshHints();

            ClearValidationErrors();
            IsPreviewStale = false;
            StatusMessage = Mode == NodeEditorMode.Create
                ? "填写节点信息后点击“保存节点”；节点身份随后在“节点变量”页维护。"
                : "修改后点击“保存节点”；接口与隧道配置保持不变。";
            RefreshPreview();
        }

        /// <summary>
        /// Attempts to build.
        /// </summary>
        /// <param name="result">The optional result.</param>
        /// <param name="errors">The errors.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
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
            var connection = BuildConnection(problems);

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
                Identity = _identity,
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
                    ? IdConfWriter.Create(_identity, name)
                    : IdConfWriter.Update(existingIdentityContent, _identity, name);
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

        /// <summary>
        /// Saves the the value.
        /// </summary>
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

        /// <summary>
        /// Determines whether cel.
        /// </summary>
        [RelayCommand]
        private void Cancel()
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Adds the variable.
        /// </summary>
        [RelayCommand]
        private void AddVariable()
        {
            if (Variables.Count >= MaxVariables)
            {
                StatusMessage = $"自定义变量不能超过 {MaxVariables} 项。";
                return;
            }

            var row = new NodeVariableRowViewModel(string.Empty, string.Empty, NodeVariableKind.Custom);
            row.RemoveRequested += OnVariableRemoveRequested;
            row.PropertyChanged += OnVariableRowPropertyChanged;
            Variables.Add(row);
        }

        /// <summary>
        /// Refreshes the preview.
        /// </summary>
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

        /// <summary>
        /// Applies the preview.
        /// </summary>
        /// <param name="content">The content.</param>
        private void ApplyPreview(NodeEditorPreviewContent content)
        {
            PeerPreviewText = content.PeerText;
            BlocksPreviewText = content.BlocksText;
            BirdConfPreviewText = content.BirdConfText;
            PreviewStatus = content.Status;
        }

        /// <summary>
        /// Handles the property Changed event or notification.
        /// </summary>
        /// <param name="e">The event arguments.</param>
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

            if (!_isUpdatingPreview)
            {
                IsPreviewStale = true;
            }
        }

        /// <summary>
        /// Loads the connection.
        /// </summary>
        /// <param name="connection">The optional connection.</param>
        /// <param name="legacyConnection">The optional legacy Connection.</param>
        /// <param name="settings">The settings.</param>
        private void LoadConnection(
            NodeConnectionSettings? connection,
            ConnectionProfileModel? legacyConnection,
            AppSettings settings)
        {
            IsConnectionImported = false;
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

        /// <summary>
        /// Loads the legacy Connection.
        /// </summary>
        /// <param name="legacy">The legacy.</param>
        private void LoadLegacyConnection(ConnectionProfileModel legacy)
        {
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

        /// <summary>
        /// Loads the variables.
        /// </summary>
        /// <param name="existingVariables">The optional existing Variables.</param>
        /// <param name="identity">The identity.</param>
        private void LoadVariables(Dictionary<string, string>? existingVariables, NodeIdentity identity)
        {
            foreach (var row in Variables)
            {
                row.RemoveRequested -= OnVariableRemoveRequested;
                row.PropertyChanged -= OnVariableRowPropertyChanged;
            }

            Variables.Clear();

            var custom = new Dictionary<string, string>(StringComparer.Ordinal);
            AddCustomVariables(custom, existingVariables);
            AddCustomVariables(custom, identity.ExtraDefines);

            foreach (var pair in custom)
            {
                var row = new NodeVariableRowViewModel(pair.Key, pair.Value, NodeVariableKind.Custom);
                row.RemoveRequested += OnVariableRemoveRequested;
                row.PropertyChanged += OnVariableRowPropertyChanged;
                Variables.Add(row);
            }
        }

        /// <summary>
        /// Adds the custom Variables.
        /// </summary>
        /// <param name="target">The target.</param>
        /// <param name="source">The optional source.</param>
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

        /// <summary>
        /// Refreshes the hints.
        /// </summary>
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

        /// <summary>
        /// Builds the path Hint.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <param name="emptyHint">The empty Hint.</param>
        /// <returns>The resulting string.</returns>
        private static string BuildPathHint(string? value, string emptyHint)
        {
            return string.IsNullOrWhiteSpace(value) ? emptyHint : "留空则继承：" + value;
        }

        /// <summary>
        /// Builds the variables.
        /// </summary>
        /// <param name="problems">The problems.</param>
        /// <returns>The resulting dictionary&lt;string, string&gt;.</returns>
        private Dictionary<string, string> BuildVariables(List<string> problems)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            var customCount = 0;
            foreach (var row in Variables)
            {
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
                    problems.Add($"变量“{name}”与内置变量重名，内置变量由节点身份自动生成。");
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

        /// <summary>
        /// Builds the daemon connection settings. The connection is always persisted with the node;
        /// the SSH tunnel fields are only required (and only validated) when the tunnel is enabled,
        /// while client key paths and the pinned fingerprint may stay empty and are resolved or
        /// reported by <see cref="NodeConnectionResolver"/> when connecting. Client identity fields
        /// are only validated for the selected authentication method, which is also the only method
        /// whose fields the editor shows; the other method keeps its values without blocking saving.
        /// </summary>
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

            var sshPort = UseSshTunnel
                ? ParsePort(SshPortText, "SSH 端口", problems)
                : ParsePortOrDefault(SshPortText, ConnectionProfileModel.DefaultSshPort);
            var remotePort = UseSshTunnel
                ? ParsePort(RemotePortText, "远程 daemon 端口", problems)
                : ParsePortOrDefault(RemotePortText, ConnectionProfileModel.DefaultRemotePort);

            var sshHost = SshHost.Trim();
            var sshUser = SshUser.Trim();
            if (UseSshTunnel)
            {
                if (sshHost.Length == 0)
                {
                    problems.Add("使用 SSH 隧道时必须填写 SSH 主机。");
                }
                else if (!IsValidServerName(sshHost))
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
            else
            {
                if (sshHost.Length > 0 && !IsValidServerName(sshHost))
                {
                    problems.Add("SSH 主机格式无效。");
                }

                if (sshUser.Length > 0 && !SshUserRegex().IsMatch(sshUser))
                {
                    problems.Add("SSH 用户名格式无效：只允许字母、数字、_ . @ + -，最长 64 个字符。");
                }
            }

            var fingerprint = NormalizeFingerprint(PinnedPgpFingerprint);
            if (fingerprint.Length > 0 && !FingerprintRegex().IsMatch(fingerprint))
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
                        problems.Add(
                            $"固定 PGP 指纹与公钥不匹配：公钥指纹为 {keyFingerprint}；如需修改固定 PGP 公钥，请选择「PGP 密钥」认证方式。");
                    }
                }
                catch (Exception exception)
                {
                    problems.Add(
                        "固定 PGP 公钥无法解析（选择「PGP 密钥」认证方式可编辑）：" + exception.Message);
                }
            }

            // Only the selected authentication method's client identity is validated, matching
            // NodeConnectionResolver. The hidden method keeps its values for the next switch.
            var authenticationMethod = SelectedAuthMethod?.Method ?? AuthenticationMethod.OpenPgp;
            var pgpSecretKeyPath = ClientPgpSecretKeyPath.Trim();
            var sshPrivateKeyPath = ClientSshPrivateKeyPath.Trim();
            var principal = ClientSshPrincipal.Trim();
            if (authenticationMethod == AuthenticationMethod.OpenPgp)
            {
                ValidateOptionalPath(pgpSecretKeyPath, "节点 PGP 私钥路径", problems);
            }
            else
            {
                ValidateOptionalPath(sshPrivateKeyPath, "节点 SSH 私钥路径", problems);
                if (principal.Length > 0 && !SshPrincipalRegex().IsMatch(principal))
                {
                    problems.Add("SSH principal 格式无效：只允许字母、数字、_ . @ + -，最长 128 个字符。");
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
                AuthenticationMethod = authenticationMethod,
                PinnedPgpFingerprint = fingerprint,
                PinnedPgpPublicKeyArmored = publicKey,
                ClientPgpSecretKeyPath = pgpSecretKeyPath,
                ClientSshPrincipal = principal,
                ClientSshPrivateKeyPath = sshPrivateKeyPath
            };
        }

        /// <summary>
        /// Determines whether valid Server Name.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        private static bool IsValidServerName(string value)
        {
            return value.Length <= MaxServerNameLength &&
                   !value.Any(char.IsWhiteSpace) &&
                   !value.Contains(';') &&
                   !value.Contains('/');
        }

        /// <summary>
        /// Performs parse Port.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="label">The label.</param>
        /// <param name="problems">The problems.</param>
        /// <returns>The int.</returns>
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

        /// <summary>
        /// Performs parse Port Or Default.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <param name="fallback">The fallback.</param>
        /// <returns>The int.</returns>
        private static int ParsePortOrDefault(string text, int fallback)
        {
            return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) &&
                   port is > 0 and <= 65535
                ? port
                : fallback;
        }

        /// <summary>
        /// Validates the optional Path.
        /// </summary>
        /// <param name="path">The path to the resource.</param>
        /// <param name="label">The label.</param>
        /// <param name="problems">The problems.</param>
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

        /// <summary>
        /// Determines whether valid Base Url.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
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

        /// <summary>
        /// Performs normalize Fingerprint.
        /// </summary>
        /// <param name="fingerprint">The fingerprint.</param>
        /// <returns>The string.</returns>
        private static string NormalizeFingerprint(string fingerprint)
        {
            return new string(
                    fingerprint
                        .Where(static character => !char.IsWhiteSpace(character) && character != ':')
                        .ToArray())
                .ToUpperInvariant();
        }

        /// <summary>
        /// Gets the existing Identity Block Content.
        /// </summary>
        /// <param name="name">The name to use.</param>
        /// <returns>The resulting string, or `null` when unavailable.</returns>
        private string? GetExistingIdentityBlockContent(string name)
        {
            if (Snapshot is null || !Snapshot.NodeBlocks.TryGetValue(name, out var blocks))
            {
                return null;
            }

            return blocks.Blocks.FirstOrDefault(
                static block => string.Equals(block.Id, "node.id", StringComparison.Ordinal))?.Content;
        }

        /// <summary>
        /// Builds the fallback Preview.
        /// </summary>
        /// <param name="result">The result.</param>
        /// <returns>The resulting node Editor Preview Content.</returns>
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

        /// <summary>
        /// Handles the variable Remove Requested event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnVariableRemoveRequested(object? sender, EventArgs e)
        {
            if (sender is not NodeVariableRowViewModel row || !row.IsCustom)
            {
                return;
            }

            row.RemoveRequested -= OnVariableRemoveRequested;
            row.PropertyChanged -= OnVariableRowPropertyChanged;
            Variables.Remove(row);
        }

        /// <summary>
        /// Handles the variable Row Property Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnVariableRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!_isUpdatingPreview &&
                e.PropertyName is nameof(NodeVariableRowViewModel.Name) or nameof(NodeVariableRowViewModel.Value))
            {
                IsPreviewStale = true;
            }
        }

        /// <summary>
        /// Sets the validation Errors.
        /// </summary>
        /// <param name="problems">The problems.</param>
        private void SetValidationErrors(List<string> problems)
        {
            Errors = problems;
            HasErrors = problems.Count > 0;
            ErrorText = string.Join(Environment.NewLine, problems);
        }

        /// <summary>
        /// Clears the validation Errors.
        /// </summary>
        private void ClearValidationErrors()
        {
            Errors = [];
            HasErrors = false;
            ErrorText = string.Empty;
        }

        /// <summary>
        /// Performs variable Name Regex.
        /// </summary>
        /// <returns>The regex.</returns>
        [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
        private static partial Regex VariableNameRegex();

        /// <summary>
        /// Performs fingerprint Regex.
        /// </summary>
        /// <returns>The regex.</returns>
        [GeneratedRegex("^(?:[0-9A-F]{40}|[0-9A-F]{64})$", RegexOptions.CultureInvariant)]
        private static partial Regex FingerprintRegex();

        /// <summary>
        /// Performs ssh User Regex.
        /// </summary>
        /// <returns>The regex.</returns>
        [GeneratedRegex("^[A-Za-z0-9._@+-]{1,64}$", RegexOptions.CultureInvariant)]
        private static partial Regex SshUserRegex();

        /// <summary>
        /// Performs ssh Principal Regex.
        /// </summary>
        /// <returns>The regex.</returns>
        [GeneratedRegex("^[A-Za-z0-9._@+-]{1,128}$", RegexOptions.CultureInvariant)]
        private static partial Regex SshPrincipalRegex();
    }
}
