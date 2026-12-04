using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// View model that manages block Editor state and user interactions.
/// </summary>
public sealed partial class BlockEditorViewModel : WorkspaceViewModel
{
    /// <summary>
    /// Backing field that stores the project.
    /// </summary>
    private readonly IProjectService _project;
    /// <summary>
    /// Backing field that stores the kinds.
    /// </summary>
    private readonly IReadOnlyList<BlockKindOption> _kinds = BlockKindOption.All;
    /// <summary>
    /// Backing field that stores the row.
    /// </summary>
    private BlockRowViewModel? _row;

    /// <summary>The current node targeted by a change to node scope.</summary>
    private string? _scopeNodeName;

    /// <summary>Applies a scope change to the workspace snapshot.</summary>
    private Action<BlockRowViewModel, BirdBlockScope>? _moveScope;
    /// <summary>
    /// Backing field that stores the is Syncing.
    /// </summary>
    private bool _isSyncing;

    /// <summary>
    /// Backing field for the has Block observable property.
    /// </summary>
    [ObservableProperty]
    private bool _hasBlock;

    /// <summary>
    /// Backing field for the is Global observable property.
    /// </summary>
    [ObservableProperty]
    private bool _isGlobal;

    /// <summary>
    /// Backing field for the block Id observable property.
    /// </summary>
    [ObservableProperty]
    private string _blockId = string.Empty;

    /// <summary>
    /// Backing field for the scope Label observable property.
    /// </summary>
    [ObservableProperty]
    private string _scopeLabel = string.Empty;

    /// <summary>The scope chosen for the next save.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScopeNotice), nameof(HasScopeNotice))]
    private BlockScopeOption? _selectedScope;

    /// <summary>
    /// Backing field for the title observable property.
    /// </summary>
    [ObservableProperty]
    private string _title = string.Empty;

    /// <summary>
    /// Backing field for the selected Kind observable property.
    /// </summary>
    [ObservableProperty]
    private BlockKindOption? _selectedKind;

    /// <summary>
    /// Backing field for the order observable property.
    /// </summary>
    [ObservableProperty]
    private int _order;

    /// <summary>
    /// Backing field for the enabled observable property.
    /// </summary>
    [ObservableProperty]
    private bool _enabled;

    /// <summary>
    /// Backing field for the content observable property.
    /// </summary>
    [ObservableProperty]
    private string _content = string.Empty;

    /// <summary>
    /// Backing field for the replaces Text observable property.
    /// </summary>
    [ObservableProperty]
    private string _replacesText = string.Empty;

    /// <summary>
    /// Backing field for the status Message observable property.
    /// </summary>
    [ObservableProperty]
    private string _statusMessage = "请选择一个配置块。";

    /// <summary>
    /// Initializes a new instance of the BlockEditorViewModel class.
    /// </summary>
    /// <param name="project">The project to use.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public BlockEditorViewModel(IProjectService project)
    {
        ArgumentNullException.ThrowIfNull(project);
        _project = project;
    }

    /// <summary>
    /// Gets or sets the kinds.
    /// </summary>
    public IReadOnlyList<BlockKindOption> Kinds => _kinds;

    /// <summary>Gets the optional one-based line to focus when the editor opens.</summary>
    public int? InitialLine { get; internal set; }

    /// <summary>Gets the one-based editor column to focus on the initial line.</summary>
    public int InitialColumn { get; internal set; } = 1;

    /// <summary>Gets the scopes offered in the block editor.</summary>
    public IReadOnlyList<BlockScopeOption> Scopes { get; } =
    [
        new(BirdBlockScope.Node, "节点块"),
        new(BirdBlockScope.Global, "全局块")
    ];

    /// <summary>Gets whether the selected block can change scope.</summary>
    public bool CanChangeScope => _scopeNodeName is not null && _moveScope is not null &&
        _row is { PeerTemplate: null } row && (row.IsGlobal || row.Id != ProjectService.IdentityBlockId);

    /// <summary>Gets the effect of the selected scope or the reason it cannot be changed.</summary>
    public string ScopeNotice
    {
        get
        {
            if (_row is not { } row)
            {
                return string.Empty;
            }

            if (row.IsNode && row.Id == ProjectService.IdentityBlockId)
            {
                return "节点身份块由节点身份设置维护。";
            }

            if (SelectedScope?.Value == BirdBlockScope.Global)
            {
                return row.ReplacesGlobalBlockId is null
                    ? "全局块会参与所有节点的合并结果。"
                    : "改为全局块后，将清除此块的全局替换关系。";
            }

            return row.IsGlobal && SelectedScope?.Value == BirdBlockScope.Node
                ? $"保存后仅由节点“{_scopeNodeName}”使用。此块原有的节点级停用和替换关系会清除。"
                : string.Empty;
        }
    }

    /// <summary>Gets whether a scope notice is available.</summary>
    public bool HasScopeNotice => ScopeNotice.Length > 0;

    /// <summary>
    /// Gets or sets the enabled Label.
    /// </summary>
    public string EnabledLabel => IsGlobal ? "全局启用（所有节点）" : "启用此块";

    /// <summary>
    /// Raised when the editor requests its host window to close.
    /// </summary>
    public event EventHandler? CloseRequested;

    /// <summary>
    /// Requests the host window to close.
    /// </summary>
    [RelayCommand]
    private void Close()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Raised when saved occurs.
    /// </summary>
    public event EventHandler? Saved;

    /// <summary>
    /// Raises the project Saved notification.
    /// </summary>
    public void NotifyProjectSaved()
    {
        if (HasBlock)
        {
            StatusMessage = "已保存到项目。";
        }
    }

    /// <summary>Loads the selected block and the workspace context needed to change scope.</summary>
    /// <param name="row">The selected block, if any.</param>
    /// <param name="scopeNodeName">The node currently shown in the workspace.</param>
    /// <param name="moveScope">The operation that moves the block to its selected scope.</param>
    public void Load(
        BlockRowViewModel? row,
        string? scopeNodeName = null,
        Action<BlockRowViewModel, BirdBlockScope>? moveScope = null)
    {
        _scopeNodeName = scopeNodeName;
        _moveScope = moveScope;
        if (_row is not null)
        {
            _row.PropertyChanged -= OnRowPropertyChanged;
        }

        _row = row;
        if (_row is not null)
        {
            _row.PropertyChanged += OnRowPropertyChanged;
        }

        _isSyncing = true;
        try
        {
            HasBlock = row is not null;
            IsGlobal = row?.IsGlobal ?? false;
            BlockId = row?.Id ?? string.Empty;
            DiscardScopeChange();
            ScopeLabel = SelectedScope?.Label ?? string.Empty;
            Title = row?.Title ?? string.Empty;
            SelectedKind = row is null ? null : BlockKindOption.Find(row.Kind);
            Order = row?.Order ?? 0;
            Enabled = row?.Enabled ?? false;
            Content = row?.Content ?? string.Empty;
            ReplacesText = row?.ReplacesGlobalBlockId is null
                ? "无替换关系"
                : $"替换全局块 {row.ReplacesGlobalBlockId}";
            StatusMessage = row is null
                ? "请选择一个配置块。"
                : "修改后点击“保存到项目”写入磁盘。";
        }
        finally
        {
            _isSyncing = false;
        }

        OnPropertyChanged(nameof(CanChangeScope));
        OnPropertyChanged(nameof(ScopeNotice));
        OnPropertyChanged(nameof(HasScopeNotice));
        SaveToProjectCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Restores the current scope when a scope choice has not been saved.</summary>
    internal void DiscardScopeChange()
    {
        SelectedScope = Scopes.FirstOrDefault(option => option.Value == _row?.Scope);
    }

    /// <summary>
    /// Handles the has Block Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnHasBlockChanged(bool value)
    {
        SaveToProjectCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Handles the is Global Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnIsGlobalChanged(bool value)
    {
        OnPropertyChanged(nameof(EnabledLabel));
    }

    /// <summary>
    /// Handles the title Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnTitleChanged(string value)
    {
        PushToRow(() => _row!.Title = value);
    }

    /// <summary>
    /// Handles the selected Kind Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnSelectedKindChanged(BlockKindOption? value)
    {
        if (value is not null)
        {
            PushToRow(() => _row!.Kind = value.Value);
        }
    }

    /// <summary>
    /// Handles the order Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnOrderChanged(int value)
    {
        PushToRow(() => _row!.Order = value);
    }

    /// <summary>
    /// Handles the enabled Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnEnabledChanged(bool value)
    {
        PushToRow(() => _row!.Enabled = value);
    }

    /// <summary>
    /// Handles the content Changed event or notification.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    partial void OnContentChanged(string value)
    {
        PushToRow(() => _row!.Content = value);
    }

    /// <summary>
    /// Saves the to Project.
    /// </summary>
    /// <returns>The task.</returns>
    [RelayCommand(CanExecute = nameof(CanSaveToProject))]
    private async Task SaveToProject()
    {
        if (!_project.IsLoaded)
        {
            StatusMessage = "尚未加载项目，无法保存。";
            return;
        }

        try
        {
            if (_row is { } row && SelectedScope is { } scope && scope.Value != row.Scope)
            {
                if (!CanChangeScope || _moveScope is not { } moveScope)
                {
                    throw new InvalidOperationException("当前配置块无法更改作用域。");
                }

                moveScope(row, scope.Value);
            }

            StatusMessage = "正在保存到项目 ...";
            await Task.Run(() => _project.Save());
            StatusMessage = "已保存到项目。";
            Saved?.Invoke(this, EventArgs.Empty);
            Notify("Bird 配置块", StatusMessage);
        }
        catch (Exception ex)
        {
            StatusMessage = "保存失败：" + ex.Message;
            Notify("Bird 配置块", StatusMessage, NotificationSeverity.Error);
        }
    }

    /// <summary>
    /// Determines whether save To Project.
    /// </summary>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private bool CanSaveToProject()
    {
        return HasBlock && _project.IsLoaded;
    }

    /// <summary>
    /// Performs push To Row.
    /// </summary>
    /// <param name="update">The update.</param>
    private void PushToRow(Action update)
    {
        if (_isSyncing || _row is null)
        {
            return;
        }

        StatusMessage = "有未保存的修改。";
        update();
    }

    /// <summary>
    /// Handles the row Property Changed event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_row is null || _isSyncing)
        {
            return;
        }

        StatusMessage = "有未保存的修改。";
        _isSyncing = true;
        try
        {
            switch (e.PropertyName)
            {
                case nameof(BlockRowViewModel.Title):
                    Title = _row.Title;
                    break;
                case nameof(BlockRowViewModel.Kind):
                    SelectedKind = BlockKindOption.Find(_row.Kind);
                    break;
                case nameof(BlockRowViewModel.Order):
                    Order = _row.Order;
                    break;
                case nameof(BlockRowViewModel.Enabled):
                    Enabled = _row.Enabled;
                    break;
                case nameof(BlockRowViewModel.Content):
                    Content = _row.Content;
                    break;
            }
        }
        finally
        {
            _isSyncing = false;
        }
    }
}
