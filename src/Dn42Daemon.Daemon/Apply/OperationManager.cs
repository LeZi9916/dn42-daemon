using Dn42Daemon.Contracts.Models;
using System.Collections.Concurrent;

namespace Dn42Daemon.Daemon.Apply;

/// <summary>
/// Tracks the lifecycle and progress of apply operations.
/// </summary>
public sealed class OperationManager
{
    /// <summary>
    /// The operation snapshots indexed by operation identifier.
    /// </summary>
    private readonly ConcurrentDictionary<string, OperationSnapshot> _operations = new(StringComparer.Ordinal);

    /// <summary>
    /// Creates a new operation snapshot in the given state.
    /// </summary>
    /// <param name="operationId">The unique identifier of the operation.</param>
    /// <param name="state">The initial state of the operation.</param>
    /// <returns>The newly created snapshot.</returns>
    public OperationSnapshot Create(string operationId, OperationState state)
    {
        var snapshot = new OperationSnapshot
        {
            Id = operationId,
            State = state,
            Progress = 0,
            StartedAt = DateTimeOffset.UtcNow
        };
        _operations[operationId] = snapshot;
        if (_operations.Count > 1024)
        {
            var completed = _operations.Values
                .Where(value => value.Id != operationId && value.CompletedAt is not null)
                .OrderBy(static value => value.CompletedAt)
                .Take(Math.Max(0, _operations.Count - 1024));
            foreach (var old in completed)
            {
                _operations.TryRemove(old.Id, out _);
            }
        }

        return snapshot;
    }

    /// <summary>
    /// Updates the state and progress of an existing operation.
    /// </summary>
    /// <param name="operationId">The unique identifier of the operation.</param>
    /// <param name="state">The new state of the operation.</param>
    /// <param name="progress">The completion percentage, from 0 to 100.</param>
    /// <param name="result">The optional result payload for a completed operation.</param>
    /// <param name="error">The optional error message for a failed operation.</param>
    /// <returns>The updated snapshot.</returns>
    public OperationSnapshot Update(
        string operationId,
        OperationState state,
        int progress,
        ApplyResult? result = null,
        string? error = null)
    {
        var snapshot = new OperationSnapshot
        {
            Id = operationId,
            State = state,
            Progress = progress,
            StartedAt = _operations.TryGetValue(operationId, out var existing) ? existing.StartedAt : DateTimeOffset.UtcNow,
            CompletedAt = state is OperationState.Succeeded or OperationState.Failed or OperationState.RolledBack or OperationState.RollbackFailed or OperationState.RecoveryRequired
                ? DateTimeOffset.UtcNow
                : null,
            Error = error,
            Result = result
        };
        _operations[operationId] = snapshot;
        return snapshot;
    }

    /// <summary>Releases the matching completed snapshot after its outcome has been persisted.</summary>
    /// <param name="snapshot">The exact snapshot recorded in the durable receipt.</param>
    internal void ReleaseCompleted(OperationSnapshot snapshot)
    {
        if (snapshot.CompletedAt is not null)
        {
            _operations.TryRemove(new KeyValuePair<string, OperationSnapshot>(snapshot.Id, snapshot));
        }
    }

    /// <summary>
    /// Gets the snapshot for an operation identifier.
    /// </summary>
    /// <param name="operationId">The unique identifier of the operation.</param>
    /// <returns>The snapshot, or <see langword="null"/> when the operation is unknown.</returns>
    public OperationSnapshot? Get(string operationId)
    {
        return _operations.TryGetValue(operationId, out var snapshot) ? snapshot : null;
    }

    /// <summary>
    /// Lists all operation snapshots, most recently started first.
    /// </summary>
    /// <returns>A read-only list of operation snapshots.</returns>
    public IReadOnlyList<OperationSnapshot> List()
    {
        return _operations.Values.OrderByDescending(static operation => operation.StartedAt).ToList();
    }
}
