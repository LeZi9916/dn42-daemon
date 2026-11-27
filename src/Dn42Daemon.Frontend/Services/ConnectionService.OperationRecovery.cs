using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Frontend.Services;

public sealed partial class ConnectionService
{
    /// <summary>Owns the local durable receipts for daemon operations.</summary>
    private readonly TrackedDaemonOperationStore _trackedStore = new();

    /// <inheritdoc />
    public DaemonOperationTarget? ActiveOperationTarget =>
        IsConnected && ActiveProfile is { } profile ? DaemonOperationTarget.FromProfile(_profiles.StorePath, profile) : null;

    /// <inheritdoc />
    public event EventHandler? TrackedOperationsChanged;

    /// <inheritdoc />
    public IReadOnlyList<TrackedDaemonOperation> GetTrackedOperations()
    {
        if (ActiveOperationTarget is not { } target)
        {
            return [];
        }

        try
        {
            return _trackedStore.List(target.ProjectScope).Where(record => record.Target == target).ToArray();
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            return [];
        }
    }

    /// <inheritdoc />
    public async Task<OperationSnapshot> QueryTrackedOperationAsync(
        TrackedDaemonOperation operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var connection = CaptureOperationConnection(operation.Target.NodeName);
        if (connection.Target != operation.Target || ActiveOperationTarget != connection.Target ||
            _trackedStore.Find(connection.Target, operation.OperationId) is not { } persisted)
        {
            throw TargetChanged();
        }

        var response = await TrackSupportAsync(DaemonEndpoints.Operations,
            client => client.GetOperationAsync(persisted.OperationId, cancellationToken), connection.Client)
            .ConfigureAwait(false);
        ObserveOutcome(persisted, response.Operation);
        return response.Operation;
    }

    /// <summary>Captures one specific client and its matching local project and SSH identity.</summary>
    /// <param name="nodeName">The explicit target node, or null to capture the active node.</param>
    /// <returns>The verified SSH connection and its immutable target.</returns>
    /// <exception cref="DaemonClientException">The connection or profile is no longer available.</exception>
    private OperationConnection CaptureOperationConnection(string? nodeName = null)
    {
        var scope = _profiles.StorePath;
        var client = nodeName is null ? RequireClient() : RequireClient(nodeName);
        var name = client.NodeName;
        if (!_nodeProfiles.TryGetValue(name, out var profile) ||
            !ReferenceEquals(client, _clients.GetValueOrDefault(name)) ||
            !string.Equals(_connectionScope, scope, StringComparison.Ordinal) ||
            !string.Equals(_profiles.StorePath, scope, StringComparison.Ordinal) ||
            !string.Equals(client.NodeFingerprint, profile.SshHostKeyFingerprint, StringComparison.Ordinal))
        {
            throw TargetChanged();
        }

        return new OperationConnection(client, DaemonOperationTarget.FromProfile(scope, profile));
    }

    /// <summary>Requires a pending confirmation originally observed from the verified active target.</summary>
    /// <param name="operationId">The operation the user chose to confirm or roll back.</param>
    /// <returns>The captured connection and persisted observation.</returns>
    /// <exception cref="DaemonClientException">The operation is unknown, unresolved or belongs to another target.</exception>
    private (OperationConnection Connection, TrackedDaemonOperation Record) ResolvePendingOperation(string operationId)
    {
        var connection = CaptureOperationConnection();
        var record = _trackedStore.Find(connection.Target, operationId);
        if (record is null || record.State != TrackedOperationState.AwaitingConfirmation)
        {
            throw TargetChanged();
        }

        return (connection, record);
    }

    /// <summary>Persists the exact operation and target before dispatch and reconciles the returned outcome.</summary>
    /// <typeparam name="T">The daemon response type.</typeparam>
    /// <param name="connection">The already verified, immutable destination.</param>
    /// <param name="operationId">The durable ID to send in the HTTP request.</param>
    /// <param name="action">The type of action recorded in the receipt.</param>
    /// <param name="snapshot">Extracts the operation from the response.</param>
    /// <param name="send">Dispatches the action once, on the captured client.</param>
    /// <param name="cancellationToken">Allows a canceled action to stop before submission.</param>
    /// <param name="previous">The prior confirmed pending state to keep on a definitive rejection.</param>
    /// <returns>The correlated daemon response.</returns>
    /// <exception cref="DaemonClientException">The operation is rejected, unresolved or cannot be recorded locally.</exception>
    /// <exception cref="OperationCanceledException">The action is canceled before transmission.</exception>
    private async Task<T> TrackWriteAsync<T>(
        OperationConnection connection,
        string operationId,
        string action,
        Func<T, OperationSnapshot?> snapshot,
        Func<DaemonClient, string, Task<T>> send,
        CancellationToken cancellationToken,
        TrackedDaemonOperation? previous = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var receipt = new TrackedDaemonOperation(operationId, connection.Target, action,
            TrackedOperationState.Unknown, DateTimeOffset.UtcNow, Guid.NewGuid());
        try
        {
            if (previous is null)
            {
                _trackedStore.Save(receipt);
            }
            else if (!_trackedStore.Complete(previous, receipt))
            {
                throw TargetChanged();
            }
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            throw new DaemonClientException("operation_journal_unavailable",
                "The operation could not be recorded locally, so the request was not sent.", exception);
        }

        T response;
        try
        {
            response = await send(connection.Client, operationId).ConfigureAwait(false);
        }
        catch (DaemonClientException exception) when (exception.Code == "operation_outcome_unknown")
        {
            TrackedOperationsChanged?.Invoke(this, EventArgs.Empty);
            if (!connection.Client.IsConnected)
            {
                RaiseConnectionChanged();
            }

            throw;
        }
        catch
        {
            CompleteReceipt(receipt, previous);
            throw;
        }

        if (snapshot(response) is not { } operation || operation.Id != operationId)
        {
            TrackedOperationsChanged?.Invoke(this, EventArgs.Empty);
            throw new DaemonClientException("operation_outcome_unknown", "The daemon did not confirm the operation outcome.")
            {
                OperationId = operationId
            };
        }

        ObserveOutcome(receipt, operation);
        return response;
    }

    /// <summary>Retains an existing remote pending operation under the target that actually reported it.</summary>
    /// <param name="target">The captured verified connection that supplied the state.</param>
    /// <param name="pending">Any pending operation reported by that connection.</param>
    private void RememberPending(DaemonOperationTarget target, PendingConfirmation? pending)
    {
        if (pending is null || !TrackedDaemonOperationStore.IsOperationId(pending.OperationId))
        {
            return;
        }

        try
        {
            var receipt = new TrackedDaemonOperation(pending.OperationId, target, "pending",
                TrackedOperationState.AwaitingConfirmation, DateTimeOffset.UtcNow, Guid.NewGuid());
            if (_trackedStore.Remember(receipt))
            {
                TrackedOperationsChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            // Reading state is still useful. A later confirmation cannot be dispatched without its target receipt.
        }
    }

    /// <summary>Updates a durable receipt from an authenticated operation snapshot.</summary>
    /// <param name="receipt">The previously persisted operation observation.</param>
    /// <param name="operation">The matching status reported by the daemon.</param>
    private void ObserveOutcome(TrackedDaemonOperation receipt, OperationSnapshot operation)
    {
        var state = operation.State switch
        {
            OperationState.AwaitingConfirmation => TrackedOperationState.AwaitingConfirmation,
            OperationState.RecoveryRequired or OperationState.RollbackFailed => TrackedOperationState.RecoveryRequired,
            OperationState.Queued or OperationState.Validating or OperationState.Applying => TrackedOperationState.Unknown,
            _ => (TrackedOperationState?)null
        };
        var updated = state is null ? null : receipt with
        {
            State = state.Value,
            ObservedAt = DateTimeOffset.UtcNow,
            Revision = Guid.NewGuid()
        };
        CompleteReceipt(receipt, updated);
    }

    /// <summary>Updates the latest receipt without turning confirmed remote success into a local failure.</summary>
    /// <param name="receipt">The original operation observation.</param>
    /// <param name="updated">The new receipt or null after a definitive terminal result.</param>
    private void CompleteReceipt(TrackedDaemonOperation receipt, TrackedDaemonOperation? updated)
    {
        try
        {
            _trackedStore.Complete(receipt, updated);
        }
        catch (Exception exception) when (IsStorageFailure(exception))
        {
            // The receipt saved before submission remains available for reconciliation.
        }

        TrackedOperationsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Identifies errors from the user-local operation store.</summary>
    /// <param name="exception">The storage exception to inspect.</param>
    /// <returns>Whether the receipt operation could fail due to storage access.</returns>
    private static bool IsStorageFailure(Exception exception)
    {
        return exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException;
    }

    /// <summary>Creates an error when a write or query cannot be tied to its original identity.</summary>
    /// <returns>The target mismatch error.</returns>
    private static DaemonClientException TargetChanged()
    {
        return new DaemonClientException("operation_target_changed",
            "Reconnect to the original project node using the original SSH host key and account, then query the operation.");
    }

    /// <summary>Captures an active client together with its independently verified identity.</summary>
    /// <param name="Client">The authenticated daemon client.</param>
    /// <param name="Target">The stable recovery target.</param>
    private sealed record OperationConnection(DaemonClient Client, DaemonOperationTarget Target);
}
