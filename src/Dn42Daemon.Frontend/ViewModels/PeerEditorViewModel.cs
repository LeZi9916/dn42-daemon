using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// View model that manages peer Editor state and user interactions.
/// </summary>
public sealed partial class PeerEditorViewModel : ObservableObject
{
    /// <summary>
    /// Shared static state for preview Fields.
    /// </summary>
    private static readonly string[] s_previewFields =
    [
        nameof(Name),
        nameof(Template),
        nameof(RemoteAddress),
        nameof(RemoteAs),
        nameof(LocalAs),
        nameof(SourceAddress),
        nameof(Description),
        nameof(Passive),
        nameof(Multihop),
        nameof(MultihopHops),
        nameof(Bfd),
        nameof(HoldTime),
        nameof(KeepaliveTime),
        nameof(Ipv4Enabled),
        nameof(Ipv4Table),
        nameof(Ipv4Import),
        nameof(Ipv4Export),
        nameof(Ipv4Extra),
        nameof(Ipv6Enabled),
        nameof(Ipv6Table),
        nameof(Ipv6Import),
        nameof(Ipv6Export),
        nameof(Ipv6Extra),
        nameof(ExtraConfig)
    ];

    /// <summary>
    /// Backing field that stores the peer.
    /// </summary>
    private PeerRowViewModel? _peer;
    /// <summary>
    /// Backing field that stores the context.
    /// </summary>
    private BirdPeerValidationContext _context = new();
    /// <summary>
    /// Backing field that stores the templates.
    /// </summary>
    private IReadOnlyList<string> _templates = [];
    /// <summary>
    /// Backing field that stores the is Updating Preview.
    /// </summary>
    private bool _isUpdatingPreview;

    /// <summary>Stores the active BGP declarations for the selected node.</summary>
    private BirdPeerInheritance _inheritance = new([]);

    /// <summary>
    /// Initializes a new instance of the PeerEditorViewModel class.
    /// </summary>
    public PeerEditorViewModel()
    {
        _isUpdatingPreview = true;
        try
        {
            ClearDraft();
        }
        finally
        {
            _isUpdatingPreview = false;
        }
    }

    /// <summary>
    /// Raised when saved occurs.
    /// </summary>
    public event EventHandler? Saved;

    /// <summary>
    /// Raised when delete Requested occurs.
    /// </summary>
    public event EventHandler? DeleteRequested;

    /// <summary>
    /// Raised when close Requested occurs.
    /// </summary>
    public event EventHandler? CloseRequested;

    /// <summary>
    /// Backing field for the has Peer observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasPeer;

    /// <summary>
    /// Backing field for the is Managed observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isManaged;

    /// <summary>
    /// Backing field for the is Global observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isGlobal;

    /// <summary>
    /// Backing field for the scope Label observable property.
    /// </summary>
    [ObservableProperty]
    private string _scopeLabel = string.Empty;

    /// <summary>
    /// Backing field for the name observable property.
    /// </summary>
    [ObservableProperty]
    private string _name = string.Empty;

    /// <summary>
    /// Backing field for the template observable property.
    /// </summary>
    [ObservableProperty]
    private string? _template;

    /// <summary>
    /// Backing field for the enabled observable property.
    /// </summary>
    [ObservableProperty]
    private bool _enabled;

    /// <summary>
    /// Backing field for the remote Address observable property.
    /// </summary>
    [ObservableProperty]
    private string _remoteAddress = string.Empty;

    /// <summary>
    /// Backing field for the remote As observable property.
    /// </summary>
    [ObservableProperty]
    private string _remoteAs = string.Empty;

    /// <summary>
    /// Backing field for the local As observable property.
    /// </summary>
    [ObservableProperty]
    private string _localAs = string.Empty;

    /// <summary>
    /// Backing field for the source Address observable property.
    /// </summary>
    [ObservableProperty]
    private string _sourceAddress = string.Empty;

    /// <summary>
    /// Backing field for the description observable property.
    /// </summary>
    [ObservableProperty]
    private string _description = string.Empty;

    /// <summary>
    /// Backing field for the passive observable property.
    /// </summary>
    [ObservableProperty]
    private bool _passive;

    /// <summary>
    /// Backing field for the multihop observable property.
    /// </summary>
    [ObservableProperty]
    private bool _multihop;

    /// <summary>
    /// Backing field for the multihop Hops observable property.
    /// </summary>
    [ObservableProperty]
    private string _multihopHops = string.Empty;

    /// <summary>
    /// Backing field for the bfd observable property.
    /// </summary>
    [ObservableProperty]
    private bool _bfd;

    /// <summary>
    /// Backing field for the hold Time observable property.
    /// </summary>
    [ObservableProperty]
    private string _holdTime = string.Empty;

    /// <summary>
    /// Backing field for the keepalive Time observable property.
    /// </summary>
    [ObservableProperty]
    private string _keepaliveTime = string.Empty;

    /// <summary>
    /// Backing field for the ipv4 Enabled observable property.
    /// </summary>
    [ObservableProperty]
    private bool _ipv4Enabled;

    /// <summary>
    /// Backing field for the ipv4 Table observable property.
    /// </summary>
    [ObservableProperty]
    private string _ipv4Table = string.Empty;

    /// <summary>
    /// Backing field for the ipv4 Import observable property.
    /// </summary>
    [ObservableProperty]
    private string _ipv4Import = string.Empty;

    /// <summary>
    /// Backing field for the ipv4 Export observable property.
    /// </summary>
    [ObservableProperty]
    private string _ipv4Export = string.Empty;

    /// <summary>
    /// Backing field for the ipv4 Extra observable property.
    /// </summary>
    [ObservableProperty]
    private string _ipv4Extra = string.Empty;

    /// <summary>
    /// Backing field for the ipv6 Enabled observable property.
    /// </summary>
    [ObservableProperty]
    private bool _ipv6Enabled;

    /// <summary>
    /// Backing field for the ipv6 Table observable property.
    /// </summary>
    [ObservableProperty]
    private string _ipv6Table = string.Empty;

    /// <summary>
    /// Backing field for the ipv6 Import observable property.
    /// </summary>
    [ObservableProperty]
    private string _ipv6Import = string.Empty;

    /// <summary>
    /// Backing field for the ipv6 Export observable property.
    /// </summary>
    [ObservableProperty]
    private string _ipv6Export = string.Empty;

    /// <summary>
    /// Backing field for the ipv6 Extra observable property.
    /// </summary>
    [ObservableProperty]
    private string _ipv6Extra = string.Empty;

    /// <summary>
    /// Backing field for the extra Config observable property.
    /// </summary>
    [ObservableProperty]
    private string _extraConfig = string.Empty;

    /// <summary>
    /// Backing field for the parse Warning observable property.
    /// </summary>
    [ObservableProperty]
    private string _parseWarning = string.Empty;

    /// <summary>
    /// Backing field for the status Message observable property.
    /// </summary>
    [ObservableProperty]
    private string _statusMessage = "请选择一个 Peer。";

    /// <summary>
    /// Backing field for the issues observable property.
    /// </summary>
    [ObservableProperty]
    private IReadOnlyList<BirdPeerValidationIssue> _issues = [];

    /// <summary>
    /// Backing field for the has Issues observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasIssues;

    /// <summary>
    /// Backing field for the has Errors observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasErrors;

    /// <summary>
    /// Backing field for the is Delete Confirm Visible observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isDeleteConfirmVisible;

    /// <summary>
    /// Backing field for the protocol Preview Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _protocolPreviewText = string.Empty;

    /// <summary>
    /// Backing field for the protocol Preview Status observable property.
    /// </summary>
    [ObservableProperty]
    private string _protocolPreviewStatus = "填写名称后生成 protocol 预览。";

    /// <summary>
    /// Backing field for the protocol Diagnostics Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _protocolDiagnosticsText = string.Empty;

    /// <summary>
    /// Backing field for the has Protocol Preview Error observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasProtocolPreviewError;

    /// <summary>
    /// Gets or sets the templates.
    /// </summary>
    public IReadOnlyList<string> Templates => _templates;

    /// <summary>Stores the effective values inherited by the draft.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInheritedSettings))]
    private string _inheritedSettingsText = string.Empty;

    /// <summary>Gets whether the selected template supplies any displayed settings.</summary>
    public bool HasInheritedSettings => InheritedSettingsText.Length > 0;

    /// <summary>
    /// Gets or sets the local As Hint.
    /// </summary>
    public string LocalAsHint => _context.DefaultLocalAsn is uint value && value > 0
        ? $"留空则继承节点 AS{value}"
        : "留空则继承模板或节点身份";

    /// <summary>
    /// Gets or sets the source Address Hint.
    /// </summary>
    public string SourceAddressHint => string.IsNullOrWhiteSpace(_context.DefaultSourceAddress4)
        ? "留空则不显式指定源地址"
        : $"留空则由 BIRD 选择；节点 IPv4 为 {_context.DefaultSourceAddress4}";

    /// <summary>
    /// Gets a value indicating whether apply is allowed.
    /// </summary>
    public bool CanApply => HasPeer && IsManaged;

    /// <summary>
    /// Gets a value indicating whether raw is active.
    /// </summary>
    public bool IsRaw => HasPeer && !IsManaged;

    /// <summary>
    /// Gets or sets the enabled Label.
    /// </summary>
    public string EnabledLabel => IsGlobal ? "全局启用（所有节点）" : "启用此 Peer";

    /// <summary>
    /// Loads the the value.
    /// </summary>
    /// <param name="peer">The peer to process.</param>
    /// <param name="context">The context.</param>
    /// <param name="inheritance">The active BGP declarations.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public void Load(
        PeerRowViewModel? peer,
        BirdPeerValidationContext context,
        BirdPeerInheritance inheritance)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(inheritance);

        _isUpdatingPreview = true;
        try
        {
            _peer = peer;
            _context = context;
            _inheritance = inheritance;
            UpdateTemplates(peer?.GetDefinition()?.Template);
            OnPropertyChanged(nameof(LocalAsHint));
            OnPropertyChanged(nameof(SourceAddressHint));

            Issues = [];
            HasIssues = false;
            HasErrors = false;
            IsDeleteConfirmVisible = false;

            HasPeer = peer is not null;
            IsManaged = peer?.IsManaged == true;
            IsGlobal = peer?.IsGlobal == true;
            ScopeLabel = peer?.ScopeLabel ?? string.Empty;
            ParseWarning = peer?.ParseWarning ?? string.Empty;
            Enabled = peer?.Block.Enabled ?? false;

            if (peer is null)
            {
                ClearDraft();
                StatusMessage = "请选择一个 Peer。";
                ApplyCommand.NotifyCanExecuteChanged();
                return;
            }

            if (!IsManaged)
            {
                ClearDraft();
                Name = peer.Name;
                StatusMessage = "该块无法结构化解析，请到 Bird 配置块页面编辑原始内容。";
                ApplyCommand.NotifyCanExecuteChanged();
                return;
            }

            LoadDefinition(peer.GetDefinition()!);
            StatusMessage = "修改字段后点击“应用 Peer”。";
            ApplyCommand.NotifyCanExecuteChanged();
        }
        finally
        {
            _isUpdatingPreview = false;
            RefreshProtocolPreview();
        }
    }

    /// <summary>Updates inherited information while keeping the user's explicit draft fields.</summary>
    /// <param name="inheritance">The active BGP declarations.</param>
    /// <param name="context">The refreshed validation context.</param>
    internal void RefreshInheritance(BirdPeerInheritance inheritance, BirdPeerValidationContext context)
    {
        _isUpdatingPreview = true;
        try
        {
            var template = Template;
            _context = context;
            _inheritance = inheritance;
            UpdateTemplates(template);
            Template = template;
        }
        finally
        {
            _isUpdatingPreview = false;
        }

        RefreshProtocolPreview();
    }

    /// <summary>Keeps the selected symbol available even when its declaration is missing.</summary>
    /// <param name="selected">The currently selected template spelling.</param>
    private void UpdateTemplates(string? selected)
    {
        _templates = !string.IsNullOrWhiteSpace(selected) && !_inheritance.Names.Contains(selected, StringComparer.Ordinal)
            ? [.. _inheritance.Names, selected]
            : _inheritance.Names;
        OnPropertyChanged(nameof(Templates));
    }

    /// <summary>
    /// Builds the definition.
    /// </summary>
    /// <returns>The resulting bird Peer Definition.</returns>
    public BirdPeerDefinition BuildDefinition()
    {
        return (_peer?.GetDefinition() ?? new BirdPeerDefinition()) with
        {
            Name = Name.Trim(),
            Template = Template?.Trim() ?? string.Empty,
            RemoteAddress = RemoteAddress.Trim(),
            RemoteAs = RemoteAs.Trim(),
            LocalAs = LocalAs.Trim(),
            SourceAddress = SourceAddress.Trim(),
            Description = Description,
            Passive = Passive,
            Multihop = Multihop,
            MultihopHops = ParseNullableInt(MultihopHops),
            MultihopExpression = ParseNullableInt(MultihopHops) is null ? MultihopHops.Trim() : string.Empty,
            Bfd = Bfd,
            HoldTime = ParseNullableInt(HoldTime),
            HoldTimeExpression = ParseNullableInt(HoldTime) is null ? HoldTime.Trim() : string.Empty,
            KeepaliveTime = ParseNullableInt(KeepaliveTime),
            KeepaliveTimeExpression = ParseNullableInt(KeepaliveTime) is null ? KeepaliveTime.Trim() : string.Empty,
            Ipv4 = (_peer?.GetDefinition()?.Ipv4 ?? new BirdPeerChannel()) with
            {
                Enabled = Ipv4Enabled,
                Table = Ipv4Table.Trim(),
                Import = Ipv4Import.Trim(),
                Export = Ipv4Export.Trim(),
                Extra = Ipv4Extra
            },
            Ipv6 = (_peer?.GetDefinition()?.Ipv6 ?? new BirdPeerChannel()) with
            {
                Enabled = Ipv6Enabled,
                Table = Ipv6Table.Trim(),
                Import = Ipv6Import.Trim(),
                Export = Ipv6Export.Trim(),
                Extra = Ipv6Extra
            },
            ExtraConfig = ExtraConfig
        };
    }

    /// <summary>
    /// Applies the the value.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApplyCommand))]
    private void Apply()
    {
        if (_peer is null || !_peer.IsManaged)
        {
            return;
        }

        var definition = BuildDefinition();
        var issues = BirdPeerConfigValidator.Validate(definition, _context);
        Issues = issues;
        HasIssues = issues.Count > 0;
        HasErrors = issues.Any(static issue => issue.Severity == BirdPeerValidationSeverity.Error);
        if (HasErrors)
        {
            StatusMessage = "存在 " + issues.Count(static issue => issue.Severity == BirdPeerValidationSeverity.Error) +
                " 个错误，修正后才能应用。";
            return;
        }

        try
        {
            var content = BirdPeerConfigWriter.Write(definition);
            _peer.Block.Content = content;
            _peer.Block.Enabled = Enabled;
            _peer.Refresh();
            StatusMessage = "已应用到项目；点击顶部“保存项目”写入磁盘。";
            Saved?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            StatusMessage = "应用失败：" + ex.Message;
        }
    }

    /// <summary>
    /// Resets the the value.
    /// </summary>
    [RelayCommand]
    private void Reset()
    {
        if (_peer is null)
        {
            return;
        }

        Load(_peer, _context, _inheritance);
        StatusMessage = "已还原为当前块内容。";
    }

    /// <summary>
    /// Clears the template.
    /// </summary>
    [RelayCommand]
    private void ClearTemplate()
    {
        Template = null;
    }

    /// <summary>
    /// Performs request Delete.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanRequestDeleteCommand))]
    private void RequestDelete()
    {
        IsDeleteConfirmVisible = true;
    }

    /// <summary>
    /// Determines whether cel Delete.
    /// </summary>
    [RelayCommand]
    private void CancelDelete()
    {
        IsDeleteConfirmVisible = false;
    }

    /// <summary>
    /// Performs confirm Delete.
    /// </summary>
    [RelayCommand]
    private void ConfirmDelete()
    {
        IsDeleteConfirmVisible = false;
        DeleteRequested?.Invoke(this, EventArgs.Empty);
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Closes the the value.
    /// </summary>
    [RelayCommand]
    private void Close()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Regenerates the protocol preview from the current draft. The preview is peer scoped and
    /// rendered with the selected node's variables, so it always matches what applying the form
    /// would write into the block.
    /// </summary>
    private void RefreshProtocolPreview()
    {
        if (_isUpdatingPreview)
        {
            return;
        }

        if (!HasPeer || _peer is null)
        {
            ProtocolPreviewText = string.Empty;
            ProtocolPreviewStatus = "选择一个 Peer 后生成 protocol 预览。";
            ProtocolDiagnosticsText = string.Empty;
            HasProtocolPreviewError = false;
            InheritedSettingsText = string.Empty;
            return;
        }

        var definition = IsManaged ? BuildDefinition() : null;
        InheritedSettingsText = DescribeInheritedSettings(definition);
        var preview = PeerProtocolPreviewBuilder.Build(definition, _peer.Block.Content, _context.Variables);
        ProtocolPreviewText = preview.Success ? preview.ProtocolText : string.Empty;
        ProtocolPreviewStatus = preview.StatusText;
        ProtocolDiagnosticsText = string.IsNullOrWhiteSpace(preview.IssuesText)
            ? preview.SyntaxText
            : preview.IssuesText + Environment.NewLine + preview.SyntaxText;
        HasProtocolPreviewError = !preview.Success;
    }

    /// <summary>Lists inherited fields without turning them into explicit editable settings.</summary>
    /// <param name="draft">The explicit draft, when the block supports structured edits.</param>
    /// <returns>The inherited values for the editor summary.</returns>
    private string DescribeInheritedSettings(BirdPeerDefinition? draft)
    {
        if (draft is null)
        {
            return string.Empty;
        }

        var effective = _inheritance.Resolve(draft);
        if (ReferenceEquals(draft, effective))
        {
            return string.Empty;
        }

        var fields = new List<string>();
        AddIfInherited(draft.RemoteAddress, effective.RemoteAddress, "远端地址");
        AddIfInherited(draft.RemoteAs, effective.RemoteAs, "远端 AS");
        AddIfInherited(draft.LocalAs, effective.LocalAs, "本地 AS");
        AddIfInherited(draft.SourceAddress, effective.SourceAddress, "源地址");
        AddIfInherited(PeerDetailsViewModel.DescribeChannel(draft.Ipv4), PeerDetailsViewModel.DescribeChannel(effective.Ipv4), "IPv4");
        AddIfInherited(PeerDetailsViewModel.DescribeChannel(draft.Ipv6), PeerDetailsViewModel.DescribeChannel(effective.Ipv6), "IPv6");
        return fields.Count == 0 ? string.Empty : "继承自模板：" + string.Join("；", fields);

        void AddIfInherited(string explicitValue, string effectiveValue, string label)
        {
            if (!string.IsNullOrWhiteSpace(effectiveValue) && effectiveValue != explicitValue)
            {
                var rendered = BirdVariableRenderer.Render(effectiveValue, _context.Variables);
                fields.Add(label + " " + (rendered.Success ? rendered.Text : effectiveValue));
            }
        }
    }

    /// <summary>
    /// Handles the property Changed event or notification.
    /// </summary>
    /// <param name="e">The event arguments.</param>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (_isUpdatingPreview || e.PropertyName is null)
        {
            return;
        }

        if (Array.IndexOf(s_previewFields, e.PropertyName) >= 0)
        {
            RefreshProtocolPreview();
        }
    }

    /// <summary>
    /// Loads the definition.
    /// </summary>
    /// <param name="peer">The peer to process.</param>
    private void LoadDefinition(BirdPeerDefinition peer)
    {
        Name = peer.Name;
        Template = string.IsNullOrWhiteSpace(peer.Template) ? null : peer.Template;
        RemoteAddress = peer.RemoteAddress;
        RemoteAs = peer.RemoteAs;
        LocalAs = peer.LocalAs;
        SourceAddress = peer.SourceAddress;
        Description = peer.Description;
        Passive = peer.Passive;
        Multihop = peer.Multihop;
        MultihopHops = peer.MultihopExpression.Length > 0 ? peer.MultihopExpression : FormatNullable(peer.MultihopHops);
        Bfd = peer.Bfd;
        HoldTime = peer.HoldTimeExpression.Length > 0 ? peer.HoldTimeExpression : FormatNullable(peer.HoldTime);
        KeepaliveTime = peer.KeepaliveTimeExpression.Length > 0 ? peer.KeepaliveTimeExpression : FormatNullable(peer.KeepaliveTime);
        Ipv4Enabled = peer.Ipv4.Enabled;
        Ipv4Table = peer.Ipv4.Table;
        Ipv4Import = peer.Ipv4.Import;
        Ipv4Export = peer.Ipv4.Export;
        Ipv4Extra = peer.Ipv4.Extra;
        Ipv6Enabled = peer.Ipv6.Enabled;
        Ipv6Table = peer.Ipv6.Table;
        Ipv6Import = peer.Ipv6.Import;
        Ipv6Export = peer.Ipv6.Export;
        Ipv6Extra = peer.Ipv6.Extra;
        ExtraConfig = peer.ExtraConfig;
    }

    /// <summary>
    /// Clears the draft.
    /// </summary>
    private void ClearDraft()
    {
        Name = string.Empty;
        Template = null;
        RemoteAddress = string.Empty;
        RemoteAs = string.Empty;
        LocalAs = string.Empty;
        SourceAddress = string.Empty;
        Description = string.Empty;
        Passive = false;
        Multihop = false;
        MultihopHops = string.Empty;
        Bfd = false;
        HoldTime = string.Empty;
        KeepaliveTime = string.Empty;
        Ipv4Enabled = false;
        Ipv4Table = string.Empty;
        Ipv4Import = string.Empty;
        Ipv4Export = string.Empty;
        Ipv4Extra = string.Empty;
        Ipv6Enabled = false;
        Ipv6Table = string.Empty;
        Ipv6Import = string.Empty;
        Ipv6Export = string.Empty;
        Ipv6Extra = string.Empty;
        ExtraConfig = string.Empty;
    }

    /// <summary>
    /// Performs parse Nullable Int.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The resulting int, or `null` when unavailable.</returns>
    private static int? ParseNullableInt(string text)
    {
        return int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    /// <summary>
    /// Performs format Nullable.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    /// <returns>The string.</returns>
    private static string FormatNullable(int? value)
    {
        return value is null ? string.Empty : value.Value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Determines whether apply Command.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanApplyCommand() => CanApply;

    /// <summary>
    /// Determines whether request Delete Command.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanRequestDeleteCommand() => HasPeer;

    /// <summary>
    /// Handles the has Peer Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnHasPeerChanged(bool value)
    {
        OnPropertyChanged(nameof(IsRaw));
        ApplyCommand.NotifyCanExecuteChanged();
        RequestDeleteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Handles the is Managed Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnIsManagedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsRaw));
        OnPropertyChanged(nameof(CanApply));
        ApplyCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Handles the is Global Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnIsGlobalChanged(bool value)
    {
        OnPropertyChanged(nameof(EnabledLabel));
    }
}
