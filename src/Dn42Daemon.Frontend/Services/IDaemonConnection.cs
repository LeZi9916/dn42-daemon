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
        /// <summary>
        /// Gets a value indicating whether connected is active.
        /// </summary>
        bool IsConnected { get; }

        /// <summary>
        /// Gets or sets the node Name.
        /// </summary>
        string NodeName { get; }

        /// <summary>
        /// Gets or sets the fingerprint.
        /// </summary>
        string Fingerprint { get; }

        /// <summary>
        /// Raised when connection Changed occurs.
        /// </summary>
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

        /// <summary>
        /// Performs disconnect Async.
        /// </summary>
        /// <returns>The task.</returns>
        Task DisconnectAsync();

        /// <summary>
        /// Gets the state Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; State Snapshot&gt;.</returns>
        Task<StateSnapshot> GetStateAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Performs plan Async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Plan Result&gt;.</returns>
        Task<PlanResult> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken);

        /// <summary>
        /// Validates the async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Validate Response&gt;.</returns>
        Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken);

        /// <summary>
        /// Applies the async.
        /// </summary>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
        Task<OperationSnapshot> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken);

        /// <summary>
        /// Performs confirm Async.
        /// </summary>
        /// <param name="operationId">The operation Id.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
        Task<OperationSnapshot> ConfirmAsync(string operationId, CancellationToken cancellationToken);

        /// <summary>
        /// Performs rollback Async.
        /// </summary>
        /// <param name="operationId">The operation Id.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
        Task<OperationSnapshot> RollbackAsync(string operationId, CancellationToken cancellationToken);

        /// <summary>
        /// Gets the bird Status Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Bird Status Snapshot&gt;.</returns>
        Task<BirdStatusSnapshot> GetBirdStatusAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Gets the bird Protocols Async.
        /// </summary>
        /// <param name="includeAll">Whether include All should be applied.</param>
        /// <param name="protocolName">The optional protocol Name.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; I Read Only List&lt; Bird Protocol Row&gt;&gt;.</returns>
        Task<IReadOnlyList<BirdProtocolRow>> GetBirdProtocolsAsync(
            bool includeAll,
            string? protocolName,
            CancellationToken cancellationToken);

        /// <summary>
        /// Gets the history Async.
        /// </summary>
        /// <param name="limit">The limit.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; I Read Only List&lt; History Entry&gt;&gt;.</returns>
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

        /// <summary>
        /// Gets the network State Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Network State Response&gt;.</returns>
        Task<NetworkStateResponse> GetNetworkStateAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Gets the bird Routes Async.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Bird Routes Response&gt;.</returns>
        Task<BirdRoutesResponse> GetBirdRoutesAsync(BirdRoutesRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Gets the bird Raw Async.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Bird Raw Response&gt;.</returns>
        Task<BirdRawResponse> GetBirdRawAsync(BirdRawRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Gets the bird Config Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Generated Bird Conf Response&gt;.</returns>
        Task<GeneratedBirdConfResponse> GetBirdConfigAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Gets the audit Async.
        /// </summary>
        /// <param name="month">The optional month.</param>
        /// <param name="limit">The limit.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Audit Response&gt;.</returns>
        Task<AuditResponse> GetAuditAsync(string? month, int limit, CancellationToken cancellationToken);

        /// <summary>
        /// Gets the operation Async.
        /// </summary>
        /// <param name="operationId">The operation Id.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Operation Snapshot&gt;.</returns>
        Task<OperationSnapshot> GetOperationAsync(string operationId, CancellationToken cancellationToken);

        /// <summary>
        /// Gets the generations Async.
        /// </summary>
        /// <param name="limit">The limit.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; I Read Only List&lt; Generation Summary&gt;&gt;.</returns>
        Task<IReadOnlyList<GenerationSummary>> GetGenerationsAsync(int limit, CancellationToken cancellationToken);

        /// <summary>
        /// Returns one stored generation snapshot (block/asset descriptors included). Contents are
        /// fetched separately through <see cref="GetFilesAsync"/>.
        /// </summary>
        Task<GenerationRecord> GetGenerationAsync(long generation, CancellationToken cancellationToken);

        /// <summary>
        /// Gets the files Async.
        /// </summary>
        /// <param name="hashes">The hashes.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; I Read Only Dictionary&lt;string, byte[]&gt;&gt;.</returns>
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
        /// <summary>
        /// Performs reconcile Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Reconcile Response&gt;.</returns>
        Task<ReconcileResponse> ReconcileAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Performs rollback To Generation Async.
        /// </summary>
        /// <param name="generation">The generation.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
        Task<OperationSnapshot> RollbackToGenerationAsync(long generation, CancellationToken cancellationToken);

        /// <summary>
        /// Gets the diagnostics Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Diagnostics Response&gt;.</returns>
        Task<DiagnosticsResponse> GetDiagnosticsAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Gets the daemon Config Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; Daemon Config View&gt;.</returns>
        Task<DaemonConfigView> GetDaemonConfigAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Gets the trust Entries Async.
        /// </summary>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; I Read Only List&lt; Trust Entry&gt;&gt;.</returns>
        Task<IReadOnlyList<TrustEntry>> GetTrustEntriesAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Adds the trust Entry Async.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Trust Mutation Response&gt;.</returns>
        Task<TrustMutationResponse> AddTrustEntryAsync(TrustAddRequest request, CancellationToken cancellationToken);

        /// <summary>
        /// Removes the trust Entry Async.
        /// </summary>
        /// <param name="identity">The identity.</param>
        /// <param name="method">The method.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Trust Mutation Response&gt;.</returns>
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
        /// <summary>
        /// Defines the network State constant.
        /// </summary>
        public const string NetworkState = "network/state";
        /// <summary>
        /// Defines the bird Routes constant.
        /// </summary>
        public const string BirdRoutes = "bird/routes";
        /// <summary>
        /// Defines the bird Raw constant.
        /// </summary>
        public const string BirdRaw = "bird/raw";
        /// <summary>
        /// Defines the bird Config constant.
        /// </summary>
        public const string BirdConfig = "bird/config";
        /// <summary>
        /// Defines the audit constant.
        /// </summary>
        public const string Audit = "audit";
        /// <summary>
        /// Defines the operations constant.
        /// </summary>
        public const string Operations = "operations/get";
        /// <summary>
        /// Defines the generations constant.
        /// </summary>
        public const string Generations = "generations/list";
        /// <summary>
        /// Defines the generation Content constant.
        /// </summary>
        public const string GenerationContent = "generations/get";
        /// <summary>
        /// Defines the files constant.
        /// </summary>
        public const string Files = "files";
        /// <summary>
        /// Defines the reconcile constant.
        /// </summary>
        public const string Reconcile = "reconcile";
        /// <summary>
        /// Defines the diagnostics constant.
        /// </summary>
        public const string Diagnostics = "diagnostics";
        /// <summary>
        /// Defines the daemon Config constant.
        /// </summary>
        public const string DaemonConfig = "daemon/config";
        /// <summary>
        /// Defines the trust constant.
        /// </summary>
        public const string Trust = "trust/list";
    }

    /// <summary>
    /// Stateful connection owner. It additionally exposes the active profile and per-node session
    /// management so the UI can show which node configuration is currently in use.
    /// </summary>
    public interface IConnectionService : IDaemonConnection, IDaemonQueryConnection, IDaemonAdminConnection
    {
        /// <summary>
        /// Gets or sets the active Profile.
        /// </summary>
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
        /// <summary>
        /// Gets or sets the connected Node Names.
        /// </summary>
        IReadOnlyList<string> ConnectedNodeNames { get; }

        /// <summary>
        /// Gets the state Async.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The resulting task&lt; State Snapshot&gt;.</returns>
        Task<StateSnapshot> GetStateAsync(string nodeName, CancellationToken cancellationToken);

        /// <summary>
        /// Validates the async.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Validate Response&gt;.</returns>
        Task<ValidateResponse> ValidateAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken);

        /// <summary>
        /// Performs plan Async.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Plan Result&gt;.</returns>
        Task<PlanResult> PlanAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken);

        /// <summary>
        /// Applies the async.
        /// </summary>
        /// <param name="nodeName">The node Name.</param>
        /// <param name="manifest">The manifest.</param>
        /// <param name="cancellationToken">The cancellation Token.</param>
        /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
        Task<OperationSnapshot> ApplyAsync(
            string nodeName,
            ApplyManifest manifest,
            CancellationToken cancellationToken);
    }
}
