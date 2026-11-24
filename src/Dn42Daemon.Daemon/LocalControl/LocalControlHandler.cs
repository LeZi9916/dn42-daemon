using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Apply;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Daemon.LocalControl
{
    public sealed class LocalControlHandler : ILocalControlHandler
    {
        private readonly ApplyCoordinator _apply;
        private readonly StateStore _state;

        public LocalControlHandler(ApplyCoordinator apply, StateStore state)
        {
            _apply = apply;
            _state = state;
        }

        public async Task<LocalControlResponse> HandleAsync(
            LocalControlRequest request,
            CancellationToken cancellationToken)
        {
            try
            {
                return request.Command switch
                {
                    "status" => Status(),
                    "confirm" => await ConfirmAsync(request, cancellationToken).ConfigureAwait(false),
                    "rollback" => await RollbackAsync(request, cancellationToken).ConfigureAwait(false),
                    "reconcile" => new LocalControlResponse
                    {
                        Success = true,
                        Message = "Reconcile is performed by the daemon background loop."
                    },
                    _ => new LocalControlResponse
                    {
                        Success = false,
                        Message = $"Unknown local control command '{request.Command}'."
                    }
                };
            }
            catch (Exception exception) when (exception is ApplyException or InvalidOperationException)
            {
                return new LocalControlResponse
                {
                    Success = false,
                    Message = exception.Message
                };
            }
        }

        private LocalControlResponse Status()
        {
            var state = _state.LoadState();
            var typeInfo = Dn42JsonContext.Default.GetTypeInfo(typeof(StateSnapshot)) as JsonTypeInfo<StateSnapshot>
                ?? throw new InvalidOperationException("State JSON type info is missing.");
            return new LocalControlResponse
            {
                Success = true,
                Message = state is null ? "No applied state." : "OK",
                Data = state is null ? null : JsonSerializer.Serialize(state, typeInfo)
            };
        }

        private async Task<LocalControlResponse> ConfirmAsync(
            LocalControlRequest request,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.OperationId))
            {
                return new LocalControlResponse { Success = false, Message = "operationId is required." };
            }

            var operation = await _apply.ConfirmAsync(request.OperationId, cancellationToken).ConfigureAwait(false);
            return new LocalControlResponse
            {
                Success = operation.State == OperationState.Succeeded,
                Message = operation.State.ToString()
            };
        }

        private async Task<LocalControlResponse> RollbackAsync(
            LocalControlRequest request,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.OperationId))
            {
                return new LocalControlResponse { Success = false, Message = "operationId is required." };
            }

            var operation = await _apply.RollbackAsync(request.OperationId, cancellationToken).ConfigureAwait(false);
            return new LocalControlResponse
            {
                Success = operation.State is OperationState.RolledBack or OperationState.Succeeded,
                Message = operation.State.ToString()
            };
        }
    }
}
