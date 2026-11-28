using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Frontend.ViewModels;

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
    /// Shared static state for built In Variable Names.
    /// </summary>
    private static readonly string[] s_builtInVariableNames =
        [.. BirdVariableRenderer.BuiltInVariableNames];

    /// <summary>
    /// Backing field that stores the existing Configuration.
    /// </summary>
    private NodeConfiguration? _existingConfiguration;

    /// <summary>The Bird configuration root used for previews.</summary>
    private string _birdRoot = AppSettings.DefaultBirdRoot;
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
    /// Gets a value indicating whether name Editable is active.
    /// </summary>
    public bool IsNameEditable => Mode == NodeEditorMode.Create;

    /// <summary>Gets the optional local SSH draft shown when editing an existing node.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSshProfile))]
    private SshProfileEditorViewModel? _sshProfile;

    /// <summary>Gets whether the SSH editor tab is available.</summary>
    public bool HasSshProfile => SshProfile is not null;

    /// <summary>The selected node editor tab.</summary>
    [ObservableProperty]
    private int _selectedEditorTab;

    /// <summary>Whether the save is being committed.</summary>
    [ObservableProperty]
    private bool _isSaving;

    /// <summary>Gets or sets the host operation that commits an edited node and its SSH profile.</summary>
    internal Func<NodeEditorResult, ConnectionProfileModel?, Task>? CommitEditAsync { get; set; }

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
    /// <param name="snapshot">The optional snapshot.</param>
    /// <param name="birdRoot">The optional Bird configuration root for previews.</param>
    /// <param name="sshProfile">The optional locally enrolled SSH profile.</param>
    public void Load(
        NodeConfiguration? existing,
        NodeIdentity? identity,
        ProjectSnapshot? snapshot = null,
        string? birdRoot = null,
        ConnectionProfileModel? sshProfile = null)
    {
        _birdRoot = string.IsNullOrWhiteSpace(birdRoot) ? AppSettings.DefaultBirdRoot : birdRoot;
        _existingConfiguration = existing;
        _originalName = existing?.Name ?? string.Empty;
        NodeName = existing?.Name ?? string.Empty;
        Snapshot = snapshot ?? Snapshot;
        Mode = existing is null ? NodeEditorMode.Create : NodeEditorMode.Edit;
        SshProfile = existing is null ? null : new SshProfileEditorViewModel(existing.Name, sshProfile);
        SelectedEditorTab = 0;
        _identity = identity
            ?? existing?.Identity
            ?? new NodeIdentity { Source = IdentitySource.Form };

        LoadVariables(existing?.Variables, _identity);

        ClearValidationErrors();
        IsPreviewStale = false;
        StatusMessage = Mode == NodeEditorMode.Create
            ? "填写节点信息后点击“保存节点”；节点身份随后在“节点变量”页维护。"
            : "SSH 连接设置仅保存到本机。";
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
            Connection = _existingConfiguration?.Connection,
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

    /// <summary>Validates both forms and commits the edit before asking the window to close.</summary>
    /// <returns>The task representing the save operation.</returns>
    [RelayCommand]
    private async Task SaveAsync()
    {
        if (!TryBuild(out var result, out _))
        {
            SelectedEditorTab = 0;
            return;
        }

        ConnectionProfileModel? profile = null;
        if (SshProfile?.Validate(out profile) is { } error)
        {
            SelectedEditorTab = 1;
            SetValidationErrors([error]);
            return;
        }

        IsSaving = true;
        try
        {
            if (CommitEditAsync is { } commit)
            {
                await commit(result, profile);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                          ArgumentException or InvalidOperationException)
        {
            SetValidationErrors(["保存失败：" + exception.Message]);
            return;
        }
        finally
        {
            IsSaving = false;
        }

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
            or nameof(StatusMessage)
            or nameof(IsSaving)
            or nameof(SelectedEditorTab)
            or nameof(SshProfile)
            or nameof(HasSshProfile))
        {
            return;
        }

        if (!_isUpdatingPreview)
        {
            IsPreviewStale = true;
        }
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

        var preview = BirdPreviewBuilder.Build(new BirdPreviewRequest
        {
            Snapshot = snapshot,
            NodeName = name,
            Node = result.Configuration,
            DraftBlocks = draftBlocks,
            BirdRoot = _birdRoot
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

}
