using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.ComponentModel;

namespace Dn42Daemon.Frontend.ViewModels;

public sealed partial class NetworkViewModel
{
    /// <summary>Gets the live response from the currently selected node.</summary>
    private NetworkStateResponse? _liveState;

    /// <summary>Gets the live interface and tunnel rows in display order.</summary>
    private IEnumerable<LiveResourceRowViewModel> LiveRows =>
        LiveInterfaces.Cast<LiveResourceRowViewModel>().Concat(LiveTunnels);

    /// <summary>Gets the project interface and tunnel rows in display order.</summary>
    private IEnumerable<NetworkResourceRowViewModel> DesiredRows =>
        Interfaces.Cast<NetworkResourceRowViewModel>().Concat(Tunnels);

    /// <summary>Opens the read-only interface snapshot from the live table.</summary>
    /// <param name="row">The interface selected in the live table.</param>
    /// <returns>The task that completes when the window closes.</returns>
    [RelayCommand]
    private Task ShowInterfaceDetailsAsync(LiveInterfaceRowViewModel? row)
    {
        return row is not null && SelectedNodeName is { } node && LiveInterfaces.Contains(row)
            ? _editor.ShowDetailsAsync(NetworkResourceDetailsViewModel.FromInterface(node, row))
            : Task.CompletedTask;
    }

    /// <summary>Opens the read-only tunnel snapshot from the live table.</summary>
    /// <param name="row">The tunnel selected in the live table.</param>
    /// <returns>The task that completes when the window closes.</returns>
    [RelayCommand]
    private Task ShowTunnelDetailsAsync(LiveTunnelRowViewModel? row)
    {
        return row is not null && SelectedNodeName is { } node && LiveTunnels.Contains(row)
            ? _editor.ShowDetailsAsync(NetworkResourceDetailsViewModel.FromTunnel(node, row))
            : Task.CompletedTask;
    }

    /// <summary>Determines whether the current live inventory belongs to an editable project node.</summary>
    /// <returns>Whether the inventory can be used to stage an import.</returns>
    private bool CanImportLive()
    {
        return _liveState is not null && CanEditResourcesCommand() && IsConnected &&
               string.Equals(SelectedNodeName, _connection.NodeName, StringComparison.Ordinal);
    }

    /// <summary>Checks whether a row is eligible and belongs to the current live inventory.</summary>
    /// <param name="row">The row to check.</param>
    /// <returns>Whether the row can be imported.</returns>
    private bool CanImportLiveResource(LiveResourceRowViewModel? row)
    {
        return row is { CanImport: true } && CanImportLive() && LiveRows.Contains(row);
    }

    /// <summary>Stages a single live resource for import into the project.</summary>
    /// <param name="row">The live resource to import.</param>
    [RelayCommand(CanExecute = nameof(CanImportLiveResource))]
    private void ImportLiveResource(LiveResourceRowViewModel? row)
    {
        if (row is not null && CanImportLiveResource(row))
        {
            ImportLiveResources([row]);
        }
    }

    /// <summary>Gets the live rows in the requested batch operation.</summary>
    /// <param name="kind">The originating table, or null to include both tables.</param>
    /// <returns>The rows in scope.</returns>
    private IEnumerable<LiveResourceRowViewModel> GetLiveRows(LiveResourceKind? kind)
    {
        return kind switch
        {
            LiveResourceKind.Interface => LiveInterfaces,
            LiveResourceKind.Tunnel => LiveTunnels,
            _ => LiveRows
        };
    }

    /// <summary>Checks whether eligible live rows can be selected.</summary>
    /// <param name="kind">The originating table, or null to include both tables.</param>
    /// <returns>Whether the inventory in scope contains any importable resource.</returns>
    private bool CanSelectLive(LiveResourceKind? kind)
    {
        return CanImportLive() && GetLiveRows(kind).Any(static row => row.CanImport);
    }

    /// <summary>Selects every importable row in the requested inventory.</summary>
    /// <param name="kind">The originating table, or null to include both tables.</param>
    [RelayCommand(CanExecute = nameof(CanSelectLive))]
    private void SelectLive(LiveResourceKind? kind)
    {
        foreach (var row in GetLiveRows(kind))
        {
            row.IsSelected = row.CanImport;
        }
    }

    /// <summary>Checks whether any importable rows in scope are selected.</summary>
    /// <param name="kind">The originating table, or null to include both tables.</param>
    /// <returns>Whether the selection can be staged in the project.</returns>
    private bool CanImportSelected(LiveResourceKind? kind)
    {
        return CanImportLive() && GetLiveRows(kind).Any(static row => row.CanImport && row.IsSelected);
    }

    /// <summary>Checks whether any live row in scope is selected, regardless of import eligibility.</summary>
    /// <param name="kind">The originating table, or null to include both tables.</param>
    /// <returns>Whether the selection can be cleared.</returns>
    private bool CanClearLiveSelection(LiveResourceKind? kind)
    {
        return GetLiveRows(kind).Any(static row => row.IsSelected);
    }

    /// <summary>Clears the live resource selection in scope.</summary>
    /// <param name="kind">The originating table, or null to include both tables.</param>
    [RelayCommand(CanExecute = nameof(CanClearLiveSelection))]
    private void ClearLiveSelection(LiveResourceKind? kind)
    {
        foreach (var row in GetLiveRows(kind))
        {
            row.IsSelected = false;
        }
    }

    /// <summary>Stages the selected live resources in one project update.</summary>
    /// <param name="kind">The originating table, or null to include both tables.</param>
    [RelayCommand(CanExecute = nameof(CanImportSelected))]
    private void ImportSelected(LiveResourceKind? kind)
    {
        if (CanImportSelected(kind))
        {
            ImportLiveResources([.. GetLiveRows(kind).Where(static row => row.CanImport && row.IsSelected)]);
        }
    }

    /// <summary>Builds declarations for the validated live selection and updates the project once.</summary>
    /// <param name="selection">The current live rows to import.</param>
    private void ImportLiveResources(IReadOnlyList<LiveResourceRowViewModel> selection)
    {
        var node = RequireNodeConfiguration();
        if (node is null)
        {
            return;
        }

        var interfaces = new List<InterfaceDesired>(node.Interfaces);
        var tunnels = new List<TunnelDesired>(node.Tunnels);
        foreach (var row in selection.OfType<LiveInterfaceRowViewModel>())
        {
            var applied = FindAppliedInterface(row.State);
            var id = GetImportId(applied?.Id, interfaces.Select(static item => item.Id), "iface");
            interfaces.Add(LiveResourceImport.CreateInterface(row.State, applied, id));
        }

        var needsKeys = false;
        var hasUnmanagedTunnels = false;
        foreach (var row in selection.OfType<LiveTunnelRowViewModel>())
        {
            var applied = FindAppliedTunnel(row.State);
            var id = GetImportId(applied?.Id, tunnels.Select(static item => item.Id), "tunnel");
            tunnels.Add(LiveResourceImport.CreateTunnel(row.State, applied, id));
            hasUnmanagedTunnels |= applied is null;
            needsKeys |= applied is null && row.State.Kind == TunnelKind.WireGuard;
        }

        var message = $"已导入 {interfaces.Count - node.Interfaces.Count} 个接口、{tunnels.Count - node.Tunnels.Count} 个隧道。请保存项目。";
        if (needsKeys)
        {
            message += "推送前请在密钥面板补全 WireGuard 私钥和已引用的预共享密钥。";
        }

        if (hasUnmanagedTunnels)
        {
            message += "首次推送会核对节点上的隧道配置，匹配后原地接管。";
        }

        ApplyResources(node, interfaces, tunnels, message);
    }

    /// <summary>Uses the original declaration identifier when available.</summary>
    /// <param name="appliedId">The identifier from the node's applied configuration.</param>
    /// <param name="existing">The identifiers already assigned in the project.</param>
    /// <param name="prefix">The resource type prefix for new identifiers.</param>
    /// <returns>A project identifier for the imported resource.</returns>
    private static string GetImportId(string? appliedId, IEnumerable<string> existing, string prefix)
    {
        return appliedId is not null && !existing.Contains(appliedId, StringComparer.Ordinal)
            ? appliedId
            : $"{prefix}-{Guid.NewGuid():N}";
    }

    /// <summary>Finds the applied interface declaration for the same name and kind.</summary>
    /// <param name="live">The observed interface.</param>
    /// <returns>The applied declaration, when found.</returns>
    private InterfaceDesired? FindAppliedInterface(NetworkInterfaceState live)
    {
        return _remoteState?.Resources.Interfaces.FirstOrDefault(item =>
            item.Name == live.Name && item.Kind == live.Kind && item.DesiredState != DesiredPresence.Absent);
    }

    /// <summary>Finds the applied tunnel declaration for the same name and protocol.</summary>
    /// <param name="live">The observed tunnel.</param>
    /// <returns>The applied declaration, when found.</returns>
    private TunnelDesired? FindAppliedTunnel(TunnelLiveState live)
    {
        return _remoteState?.Resources.Tunnels.FirstOrDefault(item =>
            item.Name == live.Name && item.Kind == live.Kind && item.DesiredState != DesiredPresence.Absent);
    }

    /// <summary>Explains why a live interface cannot be imported.</summary>
    /// <param name="state">The observed interface.</param>
    /// <param name="isInProject">Whether its name is already used by a project resource.</param>
    /// <param name="isTunnel">Whether the link is listed in the live tunnel inventory.</param>
    /// <returns>The reason, or null when the interface is importable.</returns>
    private string? GetInterfaceImportIssue(NetworkInterfaceState state, bool isInProject, bool isTunnel)
    {
        if (isInProject || !state.Exists || isTunnel)
        {
            return isInProject ? "项目中已有同名链路。" : !state.Exists ? "节点上不存在。" : "请从实况隧道列表导入此链路。";
        }

        var applied = FindAppliedInterface(state);
        if (applied is null && state.Kind == InterfaceKind.Physical)
        {
            if (state.LinkType is null && state.LinkKind is null)
            {
                return "未取得设备类型，请升级 daemon 后刷新实况。";
            }

            if (state.LinkType == "loopback" || state.LinkKind is not null)
            {
                return "此设备类型无法导入为项目接口。";
            }
        }

        var draft = LiveResourceImport.CreateInterface(state, applied, "import");
        var problems = NetworkResourceValidator.ValidateInterfaces([draft]);
        return problems.Count > 0 ? problems[0] : null;
    }

    /// <summary>Explains why a live tunnel cannot be imported.</summary>
    /// <param name="state">The observed tunnel.</param>
    /// <param name="isInProject">Whether its name is already used by a project resource.</param>
    /// <returns>The reason, or null when the tunnel is importable.</returns>
    private string? GetTunnelImportIssue(TunnelLiveState state, bool isInProject)
    {
        if (isInProject || !state.Exists)
        {
            return isInProject ? "项目中已有同名链路。" : "节点上不存在。";
        }

        if (state.HasUnsupportedOptions)
        {
            return state.Kind == TunnelKind.WireGuard
                ? "无法读取 WireGuard FwMark，请检查节点配置并升级 daemon 后刷新实况。"
                : "隧道使用了项目无法表示的设置。";
        }

        var applied = FindAppliedTunnel(state);
        var draft = LiveResourceImport.CreateTunnel(state, applied, "import");
        if (state.Kind == TunnelKind.WireGuard && draft.WireGuard is null)
        {
            return "未取得完整 WireGuard 配置，请刷新实况或检查节点上的 wg。";
        }
        var problems = NetworkResourceValidator.ValidateTunnels([draft]);
        return problems.Count > 0 ? problems[0] : null;
    }

    /// <summary>Checks whether any project resources can be selected.</summary>
    /// <returns>Whether the current node has editable project resources.</returns>
    private bool CanSelectDesired()
    {
        return CanEditResourcesCommand() && DesiredRows.Any();
    }

    /// <summary>Selects every project interface and tunnel for the current node.</summary>
    [RelayCommand(CanExecute = nameof(CanSelectDesired))]
    private void SelectDesired()
    {
        foreach (var row in DesiredRows)
        {
            row.IsSelected = true;
        }
    }

    /// <summary>Checks whether the project selection can be changed in a batch.</summary>
    /// <returns>Whether any editable project row is selected.</returns>
    private bool CanEditSelectedDesired()
    {
        return CanEditResourcesCommand() && DesiredRows.Any(static row => row.IsSelected);
    }

    /// <summary>Returns all selected project rows to the unselected state.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelectedDesired))]
    private void ClearDesiredSelection()
    {
        foreach (var row in DesiredRows)
        {
            row.IsSelected = false;
        }
    }

    /// <summary>Sets the selected project resources to up.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelectedDesired))]
    private void EnableSelectedDesired()
    {
        UpdateSelectedPresence(DesiredPresence.Up);
    }

    /// <summary>Sets the selected project resources to down.</summary>
    [RelayCommand(CanExecute = nameof(CanEditSelectedDesired))]
    private void DisableSelectedDesired()
    {
        UpdateSelectedPresence(DesiredPresence.Down);
    }

    /// <summary>Stages a common desired state for the selected project resources.</summary>
    /// <param name="presence">The new desired state.</param>
    private void UpdateSelectedPresence(DesiredPresence presence)
    {
        if (!CanEditSelectedDesired() || GetSelectedNodeConfiguration() is not { } node)
        {
            return;
        }

        var selectedInterfaces = Interfaces.Where(static row => row.IsSelected).Select(static row => row.Id)
            .ToHashSet(StringComparer.Ordinal);
        var selectedTunnels = Tunnels.Where(static row => row.IsSelected).Select(static row => row.Id)
            .ToHashSet(StringComparer.Ordinal);
        var interfaces = node.Interfaces.Select(item => selectedInterfaces.Contains(item.Id) && item.DesiredState != presence
            ? LiveResourceImport.WithPresence(item, presence)
            : item);
        var tunnels = node.Tunnels.Select(item => selectedTunnels.Contains(item.Id) && item.DesiredState != presence
            ? LiveResourceImport.WithPresence(item, presence)
            : item);
        ApplyResources(node, [.. interfaces], [.. tunnels]);
    }

    /// <summary>Confirms removal and stages it for the selected project resources.</summary>
    /// <returns>The task that completes after confirmation and any project update.</returns>
    [RelayCommand(CanExecute = nameof(CanEditSelectedDesired))]
    private async Task RemoveSelectedDesiredAsync()
    {
        if (!CanEditSelectedDesired() || GetSelectedNodeConfiguration() is not { } node)
        {
            return;
        }

        var retainedInterfaces = Interfaces.Where(static row => !row.IsSelected).Select(static row => row.Id)
            .ToHashSet(StringComparer.Ordinal);
        var retainedTunnels = Tunnels.Where(static row => !row.IsSelected).Select(static row => row.Id)
            .ToHashSet(StringComparer.Ordinal);
        var interfaces = node.Interfaces.Where(item => retainedInterfaces.Contains(item.Id)).ToList();
        var tunnels = node.Tunnels.Where(item => retainedTunnels.Contains(item.Id)).ToList();
        var confirmed = await _dialogs.ConfirmAsync(
            "批量移除网络资源",
            $"从节点“{node.Name}”的项目配置中移除 {node.Interfaces.Count - interfaces.Count} 个接口、" +
            $"{node.Tunnels.Count - tunnels.Count} 个隧道？保存并推送后节点会应用这些移除操作。",
            "移除",
            "取消");
        if (confirmed && ReferenceEquals(node, GetSelectedNodeConfiguration()))
        {
            ApplyResources(node, interfaces, tunnels);
        }
    }

    /// <summary>Updates batch command availability when a resource checkbox changes.</summary>
    /// <param name="sender">The row whose state changed.</param>
    /// <param name="args">The changed property.</param>
    private void OnResourceSelectionChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(NetworkResourceRowViewModel.IsSelected))
        {
            ClearLiveSelectionCommand.NotifyCanExecuteChanged();
            ImportSelectedCommand.NotifyCanExecuteChanged();
            ClearDesiredSelectionCommand.NotifyCanExecuteChanged();
            EnableSelectedDesiredCommand.NotifyCanExecuteChanged();
            DisableSelectedDesiredCommand.NotifyCanExecuteChanged();
            RemoveSelectedDesiredCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>Refreshes the controls governed by target and row selection.</summary>
    private void RefreshResourceActionCommands()
    {
        SelectLiveCommand.NotifyCanExecuteChanged();
        ClearLiveSelectionCommand.NotifyCanExecuteChanged();
        ImportLiveResourceCommand.NotifyCanExecuteChanged();
        ImportSelectedCommand.NotifyCanExecuteChanged();
        SelectDesiredCommand.NotifyCanExecuteChanged();
        ClearDesiredSelectionCommand.NotifyCanExecuteChanged();
        EnableSelectedDesiredCommand.NotifyCanExecuteChanged();
        DisableSelectedDesiredCommand.NotifyCanExecuteChanged();
        RemoveSelectedDesiredCommand.NotifyCanExecuteChanged();
    }
}
