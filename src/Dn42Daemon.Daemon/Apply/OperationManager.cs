using Dn42Daemon.Contracts.Models;
using System.Collections.Concurrent;

namespace Dn42Daemon.Daemon.Apply
{
    public sealed class OperationManager
    {
        private readonly ConcurrentDictionary<string, OperationSnapshot> _operations = new(StringComparer.Ordinal);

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
            return snapshot;
        }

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
                CompletedAt = state is OperationState.Succeeded or OperationState.Failed or OperationState.RolledBack or OperationState.RollbackFailed
                    ? DateTimeOffset.UtcNow
                    : null,
                Error = error,
                Result = result
            };
            _operations[operationId] = snapshot;
            return snapshot;
        }

        public OperationSnapshot? Get(string operationId)
        {
            return _operations.TryGetValue(operationId, out var snapshot) ? snapshot : null;
        }

        public IReadOnlyList<OperationSnapshot> List()
        {
            return _operations.Values.OrderByDescending(static operation => operation.StartedAt).ToList();
        }
    }
}
