using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Apply;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Daemon.LocalControl;

/// <summary>
/// Dispatches local control commands to the apply coordinator and state store.
/// </summary>
public sealed class LocalControlHandler : ILocalControlHandler
{
    /// <summary>
    /// The coordinator used to confirm and roll back operations.
    /// </summary>
    private readonly ApplyCoordinator _apply;

    /// <summary>
    /// The state store used to answer status requests.
    /// </summary>
    private readonly StateStore _state;

    /// <summary>
    /// Reloads the application access policy when provided by the daemon host.
    /// </summary>
    private readonly Func<LocalControlResponse>? _reloadAccess;

    /// <summary>
    /// Initializes a new instance of the <see cref="LocalControlHandler"/> class.
    /// </summary>
    /// <param name="apply">The apply coordinator.</param>
    /// <param name="state">The state store.</param>
    /// <param name="reloadAccess">An optional callback to reload the daemon access policy.</param>
    public LocalControlHandler(ApplyCoordinator apply, StateStore state, Func<LocalControlResponse>? reloadAccess = null)
    {
        _apply = apply;
        _state = state;
        _reloadAccess = reloadAccess;
    }

    /// <inheritdoc />
    public async Task<LocalControlResponse> HandleAsync(
        LocalControlRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return request.Command switch
            {
                "status" => Status(),
                "access-reload" when _reloadAccess is not null => _reloadAccess(),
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
        catch (Exception exception) when (exception is ApplyException or InvalidOperationException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return new LocalControlResponse
            {
                Success = false,
                Message = exception.Message
            };
        }
    }

    /// <summary>
    /// Reads the currently applied state and returns it as serialized response data.
    /// </summary>
    /// <returns>The status response.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the state JSON type information is missing.</exception>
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

    /// <summary>
    /// Confirms a pending network change operation.
    /// </summary>
    /// <param name="request">The request carrying the operation identifier.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task that resolves to the confirmation response.</returns>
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

    /// <summary>
    /// Rolls back a network change operation.
    /// </summary>
    /// <param name="request">The request carrying the operation identifier.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task that resolves to the rollback response.</returns>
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
