using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;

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
    /// Node-scoped read operations used by the observability pages (network state, routes, raw birdc
    /// queries, audit, generations, operation lookup). Kept separate from
    /// <see cref="IDaemonConnection"/> so the push/status pages and their test doubles do not have to
    /// grow alongside every new read endpoint.
    /// </summary>
    public interface IDaemonQueryConnection
    {
        /// <summary>
        /// Identity returned by the last successful handshake for the active node. Null when no
        /// session is open. Includes the daemon version, protocol version and advertised auth methods.
        /// </summary>
        IdentityResponse? ActiveIdentity { get; }

        /// <summary>
        /// Reads <c>/v1/health</c>. Works without a session, so it also serves as a reachability probe.
        /// </summary>
        Task<HealthResponse> GetHealthAsync(CancellationToken cancellationToken);

        Task<NetworkStateResponse> GetNetworkStateAsync(CancellationToken cancellationToken);

        Task<BirdRoutesResponse> GetBirdRoutesAsync(BirdRoutesRequest request, CancellationToken cancellationToken);

        Task<BirdRawResponse> GetBirdRawAsync(BirdRawRequest request, CancellationToken cancellationToken);

        Task<GeneratedBirdConfResponse> GetBirdConfigAsync(CancellationToken cancellationToken);

        Task<AuditResponse> GetAuditAsync(string? month, int limit, CancellationToken cancellationToken);

        Task<OperationSnapshot> GetOperationAsync(string operationId, CancellationToken cancellationToken);

        Task<IReadOnlyList<GenerationSummary>> GetGenerationsAsync(int limit, CancellationToken cancellationToken);

        /// <summary>
        /// Returns one stored generation snapshot (block/asset descriptors included). Contents are
        /// fetched separately through <see cref="GetFilesAsync"/>.
        /// </summary>
        Task<GenerationRecord> GetGenerationAsync(long generation, CancellationToken cancellationToken);

        Task<IReadOnlyDictionary<string, byte[]>> GetFilesAsync(
            IReadOnlyList<string> hashes,
            CancellationToken cancellationToken);

        /// <summary>
        /// False when this node answered <c>not_implemented</c> for <paramref name="endpointKey"/>
        /// during the current session, i.e. the daemon is older than the client. Keys live in
        /// <see cref="DaemonEndpoints"/>.
        /// </summary>
        bool IsSupported(string endpointKey);
    }

    /// <summary>
    /// Daemon operations that require an <c>Admin</c> trust entry. The client cannot learn its own
    /// role (the session protocol does not carry it), so callers attempt the call and map the
    /// <c>forbidden</c> error instead of pre-disabling the action.
    /// </summary>
    public interface IDaemonAdminConnection
    {
        Task<ReconcileResponse> ReconcileAsync(CancellationToken cancellationToken);

        Task<OperationSnapshot> RollbackToGenerationAsync(long generation, CancellationToken cancellationToken);

        Task<DiagnosticsResponse> GetDiagnosticsAsync(CancellationToken cancellationToken);

        Task<DaemonConfigView> GetDaemonConfigAsync(CancellationToken cancellationToken);

        Task<IReadOnlyList<TrustEntry>> GetTrustEntriesAsync(CancellationToken cancellationToken);

        Task<TrustMutationResponse> AddTrustEntryAsync(TrustAddRequest request, CancellationToken cancellationToken);

        Task<TrustMutationResponse> RemoveTrustEntryAsync(
            string identity,
            AuthenticationMethod method,
            CancellationToken cancellationToken);
    }

    /// <summary>
    /// Endpoint keys for <see cref="IDaemonQueryConnection.IsSupported"/>. Values are the path below
    /// <c>/v1/</c> so they line up with the daemon's route table.
    /// </summary>
    public static class DaemonEndpoints
    {
        public const string NetworkState = "network/state";
        public const string BirdRoutes = "bird/routes";
        public const string BirdRaw = "bird/raw";
        public const string BirdConfig = "bird/config";
        public const string Audit = "audit";
        public const string Operations = "operations/get";
        public const string Generations = "generations/list";
        public const string GenerationContent = "generations/get";
        public const string Files = "files";
        public const string Reconcile = "reconcile";
        public const string Diagnostics = "diagnostics";
        public const string DaemonConfig = "daemon/config";
        public const string Trust = "trust/list";
    }

    /// <summary>
    /// Stateful connection owner. It additionally exposes the active profile and per-node session
    /// management so the UI can show which node configuration is currently in use.
    /// </summary>
    public interface IConnectionService : IDaemonConnection, IDaemonQueryConnection, IDaemonAdminConnection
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
