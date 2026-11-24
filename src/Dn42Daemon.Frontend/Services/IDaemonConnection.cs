using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Daemon operations used by the view models. The interface hides <see cref="DaemonClient"/>
    /// so the UI can be tested without a live daemon.
    /// </summary>
    public interface IDaemonConnection
    {
        bool IsConnected { get; }

        string NodeName { get; }

        string Fingerprint { get; }

        event EventHandler? ConnectionChanged;

        Task<IdentityResponse> ConnectAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken);

        Task<IdentityResponse> TestAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken);

        Task DisconnectAsync();

        Task<StateSnapshot> GetStateAsync(CancellationToken cancellationToken);

        Task<PlanResult> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken);

        Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken);

        Task<OperationSnapshot> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken);

        Task<OperationSnapshot> ConfirmAsync(string operationId, CancellationToken cancellationToken);

        Task<OperationSnapshot> RollbackAsync(string operationId, CancellationToken cancellationToken);

        Task<BirdStatusSnapshot> GetBirdStatusAsync(CancellationToken cancellationToken);

        Task<IReadOnlyList<BirdProtocolRow>> GetBirdProtocolsAsync(
            bool includeAll,
            string? protocolName,
            CancellationToken cancellationToken);

        Task<IReadOnlyList<HistoryEntry>> GetHistoryAsync(int limit, CancellationToken cancellationToken);
    }

    /// <summary>
    /// Stateful connection owner. It additionally exposes the active profile so the UI can show
    /// which node configuration is currently in use.
    /// </summary>
    public interface IConnectionService : IDaemonConnection
    {
        ConnectionProfileModel? ActiveProfile { get; }
    }

    /// <summary>
    /// Optional capability for a connection service that can keep several daemon sessions open
    /// at once. Batch push uses this to address each connected node explicitly.
    /// </summary>
    public interface IMultiNodeConnection
    {
        IReadOnlyList<string> ConnectedNodeNames { get; }

        Task<StateSnapshot> GetStateAsync(string nodeName, CancellationToken cancellationToken);

        Task<ValidateResponse> ValidateAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken);

        Task<PlanResult> PlanAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken);

        Task<OperationSnapshot> ApplyAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken);
    }
}
