using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.ComponentModel;
using System.Globalization;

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

    /// <summary>Displays the full observed configuration of one interface.</summary>
    /// <param name="row">The interface selected in the live table.</param>
    /// <returns>The task that completes when the window closes.</returns>
    [RelayCommand]
    private Task ShowInterfaceDetailsAsync(LiveInterfaceRowViewModel row)
    {
        var state = row.State;
        return _dialogs.ShowMessageAsync($"接口详情 · {row.Name}", string.Join(Environment.NewLine,
            $"节点：{SelectedNodeName}",
            $"接口：{row.Name}",
            $"类型：{row.KindLabel}",
            $"链路类型：{state.LinkKind ?? state.LinkType ?? ViewModelFormat.Dash}",
            $"管理状态：{row.StateLabel}",
            $"运行状态：{state.OperationalState ?? ViewModelFormat.Dash}",
            $"MTU：{row.MtuLabel}",
            $"来源：{row.OriginLabel}",
            $"地址：{row.AddressSummary}",
            $"受管地址：{row.ManagedAddressSummary}",
            row.ImportIssue ?? "可导入项目"));
    }

    /// <summary>Displays the observed tunnel settings and complete WireGuard peer telemetry.</summary>
    /// <param name="row">The tunnel selected in the live table.</param>
    /// <returns>The task that completes when the window closes.</returns>
    [RelayCommand]
    private Task ShowTunnelDetailsAsync(LiveTunnelRowViewModel row)
    {
        var state = row.State;
        var lines = new List<string>
        {
            $"节点：{SelectedNodeName}",
            $"隧道：{row.Name}",
            $"类型：{row.KindLabel}",
            $"管理状态：{row.StateLabel}",
            $"MTU：{row.MtuLabel}",
            $"来源：{row.OriginLabel}",
            $"地址：{row.AddressSummary}"
        };

        if (state.Kind == TunnelKind.WireGuard)
        {
            lines.Add($"接口公钥：{state.WireGuardPublicKey ?? ViewModelFormat.Dash}");
            lines.Add($"监听端口：{state.WireGuardListenPort?.ToString(CultureInfo.InvariantCulture) ?? ViewModelFormat.Dash}");
            lines.Add($"Peer 数量：{row.Peers.Count}");
            foreach (var peer in state.Peers)
            {
                var formatted = new WireGuardPeerRowViewModel(peer);
                var keyStatus = peer.HasPresharedKey switch
                {
                    true => "已设置",
                    false => "未设置",
                    null => "未知"
                };
                lines.AddRange([
                    string.Empty,
                    $"Peer 公钥：{peer.PublicKey}",
                    $"端点：{formatted.EndpointLabel}",
                    $"允许的网段：{formatted.AllowedIpsLabel}",
                    $"最近握手：{formatted.HandshakeLabel}",
                    $"接收：{peer.TransferRx.ToString(CultureInfo.InvariantCulture)} 字节",
                    $"发送：{peer.TransferTx.ToString(CultureInfo.InvariantCulture)} 字节",
                    $"Keepalive：{peer.PersistentKeepalive?.ToString(CultureInfo.InvariantCulture) ?? ViewModelFormat.Dash}",
                    $"预共享密钥：{keyStatus}"
                ]);
            }
        }
        else
        {
            lines.AddRange([
                $"本地端点：{state.LocalEndpoint ?? ViewModelFormat.Dash}",
                $"远端端点：{state.RemoteEndpoint ?? ViewModelFormat.Dash}",
                $"TTL：{state.Ttl?.ToString(CultureInfo.InvariantCulture) ?? ViewModelFormat.Dash}",
                $"底层接口：{state.UnderlayInterface ?? ViewModelFormat.Dash}"
            ]);
            if (state.Kind == TunnelKind.Gre)
            {
                lines.Add($"GRE Key：{state.GreKey?.ToString(CultureInfo.InvariantCulture) ?? ViewModelFormat.Dash}");
            }
        }

        lines.Add(string.Empty);
        lines.Add(row.ImportIssue ?? "可导入项目");
        return _dialogs.ShowMessageAsync($"隧道详情 · {row.Name}", string.Join(Environment.NewLine, lines));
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

    /// <summary>Checks whether eligible live rows can be selected.</summary>
    /// <returns>Whether the current inventory contains any importable resource.</returns>
    private bool CanSelectLive()
    {
        return CanImportLive() && LiveRows.Any(static row => row.CanImport);
    }

    /// <summary>Selects every importable interface and tunnel on the current node.</summary>
    [RelayCommand(CanExecute = nameof(CanSelectLive))]
    private void SelectLive()
    {
        foreach (var row in LiveRows)
        {
            row.IsSelected = row.CanImport;
        }
    }

    /// <summary>Checks whether any importable rows are selected.</summary>
    /// <returns>Whether the selection can be staged in the project.</returns>
    private bool CanImportSelected()
    {
        return CanImportLive() && LiveRows.Any(static row => row.CanImport && row.IsSelected);
    }

    /// <summary>Clears the live resource selection.</summary>
    [RelayCommand(CanExecute = nameof(CanImportSelected))]
    private void ClearLiveSelection()
    {
        foreach (var row in LiveRows)
        {
            row.IsSelected = false;
        }
    }

    /// <summary>Stages the selected live interfaces and tunnels in one project update.</summary>
    [RelayCommand(CanExecute = nameof(CanImportSelected))]
    private void ImportSelected()
    {
        if (CanImportSelected())
        {
            ImportLiveResources([.. LiveRows.Where(static row => row.CanImport && row.IsSelected)]);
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
            return "隧道使用了项目无法表示的设置。";
        }

        var applied = FindAppliedTunnel(state);
        var draft = LiveResourceImport.CreateTunnel(state, applied, "import");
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
