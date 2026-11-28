using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Project;
using Dn42Daemon.Frontend.Services;
using System.Diagnostics;

namespace Dn42Daemon.Frontend.ViewModels;

public sealed partial class MainWindowViewModel
{
    /// <summary>Cancels the running refresh when its project or SSH session changes.</summary>
    private CancellationTokenSource? _nodeRefresh;

    /// <summary>The last reviewed generation and synchronization message for each project node.</summary>
    private readonly Dictionary<string, (long Generation, string Id, string Message)> _reviewedGenerations = new(StringComparer.Ordinal);

    /// <summary>Refreshes the active node's workspace pages in a single round.</summary>
    /// <param name="canSynchronize">Checks whether the desktop has any open editor drafts.</param>
    /// <returns>A task that completes when the round finishes or is canceled.</returns>
    internal async Task RefreshSelectedNodeAsync(Func<bool> canSynchronize)
    {
        var nodeName = _fleet.SelectedNode?.Name;
        var snapshot = _project.Snapshot;
        var root = _project.ProjectRoot;
        if (_nodeRefresh is not null || nodeName is null || snapshot is null || root is null ||
            !snapshot.Nodes.TryGetValue(nodeName, out var node) || !IsActiveNode(snapshot, nodeName))
        {
            return;
        }

        var source = new CancellationTokenSource();
        _nodeRefresh = source;
        var identity = _connection.ActiveIdentity;
        try
        {
            Trace.WriteLine($"Refreshing the selected node {nodeName}.");
            StateSnapshot? state = null;
            try
            {
                state = await _connection.GetStateAsync(source.Token);
            }
            catch (Exception exception) when (!source.IsCancellationRequested)
            {
                Trace.TraceWarning("Could not read the applied state for {0}: {1}.", nodeName, exception.GetType().Name);
            }

            if (!IsCurrent())
            {
                return;
            }

            if (state is not null && state.NodeName != nodeName)
            {
                Trace.TraceWarning("Ignoring state returned for a different node than {0}.", nodeName);
                return;
            }

            if (state is not null)
            {
                var applied = await SynchronizeDeploymentAsync(root, snapshot, node, state, canSynchronize, source.Token);
                if (applied && IsActiveNode(snapshot, nodeName))
                {
                    // Publishing the local project update rebuilds fleet rows and reselects this node.
                    // The same confirmed generation can now populate the rebuilt workspace.
                    source.Dispose();
                    source = new CancellationTokenSource();
                    _nodeRefresh = source;
                    identity = _connection.ActiveIdentity;
                }

                if (!IsCurrent())
                {
                    return;
                }

                _push.RefreshRemoteState(state);
            }

            await _network.RefreshLiveAsync(state, automatic: true, source.Token);
            await _status.RefreshStatusAsync(state, automatic: true, source.Token);
            await _audit.RefreshAuditAndGenerationsAsync(automatic: true, source.Token);
        }
        catch (Exception exception) when (source.IsCancellationRequested)
        {
            Trace.WriteLine($"Canceled refresh for {nodeName} ({exception.GetType().Name}).");
        }
        catch (Exception exception)
        {
            Trace.TraceWarning("Refresh failed for {0}: {1}.", nodeName, exception.GetType().Name);
        }
        finally
        {
            _nodeRefresh = null;
            source.Dispose();
        }

        bool IsCurrent()
        {
            return !source.IsCancellationRequested && ReferenceEquals(identity, _connection.ActiveIdentity) &&
                   IsActiveNode(snapshot, nodeName);
        }
    }

    /// <summary>Checks that the selected project node is still the active SSH target.</summary>
    /// <param name="snapshot">The project at the start of the refresh.</param>
    /// <param name="nodeName">The node at the start of the refresh.</param>
    /// <returns>Whether the node can still be refreshed.</returns>
    private bool IsActiveNode(ProjectSnapshot snapshot, string nodeName)
    {
        return !_disposed && !IsBusy && ReferenceEquals(snapshot, _project.Snapshot) &&
               _connection.IsConnected && _connection.NodeName == nodeName && _fleet.SelectedNode?.Name == nodeName;
    }

    /// <summary>Imports a newer confirmed generation when the local project is ready for an update.</summary>
    /// <param name="root">The loaded project directory.</param>
    /// <param name="snapshot">The loaded project snapshot.</param>
    /// <param name="node">The original local node configuration.</param>
    /// <param name="state">The daemon's applied state from this round.</param>
    /// <param name="canSynchronize">Checks whether the desktop has any open editor drafts.</param>
    /// <param name="cancellationToken">Cancels the import if the project or connection changes.</param>
    /// <returns>Whether project data was updated.</returns>
    private async Task<bool> SynchronizeDeploymentAsync(
        string root, ProjectSnapshot snapshot, NodeConfiguration node, StateSnapshot state,
        Func<bool> canSynchronize, CancellationToken cancellationToken)
    {
        if (state.CurrentGeneration <= 0 || state.Pending is not null)
        {
            return false;
        }

        if (_reviewedGenerations.TryGetValue(node.Name, out var reviewed) &&
            state.CurrentGeneration == reviewed.Generation && state.CurrentGenerationId == reviewed.Id)
        {
            _push.ConfigurationSyncText = reviewed.Message;
            return false;
        }

        try
        {
            var localWrite = DeployedConfigurationSync.LastLocalWrite(root, snapshot, node.Name);
            if (state.LastApply is { } apply && apply.AppliedAt <= localWrite)
            {
                _push.ConfigurationSyncText = string.Empty;
                return false;
            }

            if (!CanImport())
            {
                _push.ConfigurationSyncText = "本地正在编辑或有未保存的更改，配置同步已暂缓。";
                return false;
            }

            var generation = await _connection.GetGenerationAsync(state.CurrentGeneration, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (generation.Generation != state.CurrentGeneration || generation.GenerationId != state.CurrentGenerationId ||
                generation.CreatedAt <= localWrite)
            {
                return false;
            }

            var update = await DeployedConfigurationSync.PrepareAsync(snapshot, node, generation, _connection, cancellationToken);
            if (update.Changed)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var current = await _connection.GetStateAsync(cancellationToken);
                if (current.NodeName != node.Name || current.CurrentGenerationId != generation.GenerationId || current.Pending is not null)
                {
                    return false;
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (!CanImport() || !IsActiveNode(snapshot, node.Name) ||
                !ReferenceEquals(snapshot.Nodes.GetValueOrDefault(node.Name), node) ||
                localWrite != DeployedConfigurationSync.LastLocalWrite(root, snapshot, node.Name))
            {
                return false;
            }

            if (update.Changed)
            {
                _project.SynchronizeNodeConfiguration(node.Name, generation.Resources, update.Blocks);
                Trace.TraceInformation("Synchronized deployed generation {0} for {1}.", generation.Generation, node.Name);
            }

            var message = update.Changed ? $"已同步节点配置至远端代次 {generation.Generation}。" : string.Empty;
            message += update.SharedWarning ?? string.Empty;
            _reviewedGenerations[node.Name] = (generation.Generation, generation.GenerationId, message);
            _push.ConfigurationSyncText = message;
            if (message.Length > 0)
            {
                Notify("配置同步", node.Name + " · " + message, update.SharedWarning is not null
                    ? NotificationSeverity.Warning : NotificationSeverity.Information);
            }

            return update.Changed;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _push.ConfigurationSyncText = "配置同步失败，将在下次刷新时重试。";
            Trace.TraceWarning("Configuration sync failed for {0}, generation {1}: {2}.",
                node.Name, state.CurrentGeneration, exception.GetType().Name);
            return false;
        }

        bool CanImport()
        {
            return !_project.IsDirty && !_push.IsBusy && !_audit.IsBusy && !_network.IsBusy &&
                   _network.SecretValueDraft.Length == 0 && !_blocks.IsPeerTemplateEditorOpen && canSynchronize();
        }
    }
}
