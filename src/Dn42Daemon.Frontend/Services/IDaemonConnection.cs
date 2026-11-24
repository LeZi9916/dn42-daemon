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

        /// <summary>
        /// Opens a session for <paramref name="profile"/>. When <paramref name="persistLegacyProfile"/>
        /// is true (the default for the legacy connection page) the profile is also written to
        /// <c>connections.json</c>. Fleet/node.json callers pass false because node.json is
        /// authoritative and must not be duplicated into the legacy store.
        /// </summary>
        Task<IdentityResponse> ConnectAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken,
            bool persistLegacyProfile = true);

        /// <summary>
        /// Tests a connection without keeping the session. <paramref name="persistLegacyProfile"/>
        /// has the same meaning as on <see cref="ConnectAsync"/>.
        /// </summary>
        Task<IdentityResponse> TestAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken,
            bool persistLegacyProfile = true);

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
    /// Stateful connection owner. It additionally exposes the active profile and per-node session
    /// management so the UI can show which node configuration is currently in use.
    /// </summary>
    public interface IConnectionService : IDaemonConnection
    {
        ConnectionProfileModel? ActiveProfile { get; }

        /// <summary>
        /// Names of all nodes with an open daemon session.
        /// </summary>
        IReadOnlyList<string> ConnectedNodeNames { get; }

        /// <summary>
        /// True when a session for <paramref name="nodeName"/> is open. Matching is ordinal on the
        /// trimmed node name.
        /// </summary>
        bool IsNodeConnected(string nodeName);

        /// <summary>
        /// Closes only the session for <paramref name="nodeName"/>. If it was the active node, the
        /// active client is rebound to another connected node or cleared. Unknown nodes are ignored.
        /// </summary>
        Task DisconnectAsync(string nodeName);

        /// <summary>
        /// Selects which connected node receives the non node-scoped operations (state, plan, apply,
        /// etc.). Passing <c>null</c> or a blank name clears the active node but keeps the sessions
        /// open.
        /// </summary>
        void SetActiveNode(string? nodeName);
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
