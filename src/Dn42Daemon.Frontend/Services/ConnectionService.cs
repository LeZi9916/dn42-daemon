using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Service that provides connection operations.
/// </summary>
public sealed partial class ConnectionService : IConnectionService, IMultiNodeConnection, ITrackedDaemonOperations, IDisposable
{
    /// <summary>
    /// Backing field that stores the profiles.
    /// </summary>
    private readonly ConnectionProfileStore _profiles;

    /// <summary>Provides a new daemon client for each authenticated connection.</summary>
    private readonly Func<DaemonClient> _createClient;
    /// <summary>
    /// Backing field that stores the clients.
    /// </summary>
    private readonly Dictionary<string, DaemonClient> _clients = new(StringComparer.Ordinal);
    /// <summary>
    /// Backing field that stores the node Profiles.
    /// </summary>
    private readonly Dictionary<string, ConnectionProfileModel> _nodeProfiles = new(StringComparer.Ordinal);
    /// <summary>
    /// Backing field that stores the identities.
    /// </summary>
    private readonly Dictionary<string, DaemonInfoResponse> _identities = new(StringComparer.Ordinal);
    /// <summary>
    /// Backing field that stores the unsupported Endpoints.
    /// </summary>
    private readonly Dictionary<string, HashSet<string>> _unsupportedEndpoints = new(StringComparer.Ordinal);
    /// <summary>
    /// Backing field that stores the client.
    /// </summary>
    private DaemonClient? _client;
    /// <summary>
    /// Backing field that stores the disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    /// Invalidates connections that finish after the active project has been changed.
    /// </summary>
    private long _connectionEpoch;

    /// <summary>The local project scope that owns the cached connections.</summary>
    private string? _connectionScope;

    /// <summary>Whether the cached connections belong to the active project.</summary>
    private bool HasCurrentScope => string.Equals(_connectionScope, _profiles.StorePath, StringComparison.Ordinal);

    /// <summary>
    /// Initializes a new instance of the ConnectionService class.
    /// </summary>
    /// <param name="profiles">The profiles.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public ConnectionService(ConnectionProfileStore profiles)
        : this(profiles, static () => new DaemonClient())
    {
    }

    /// <summary>Initializes the connection owner with a transport factory.</summary>
    /// <param name="profiles">The local project profile store.</param>
    /// <param name="createClient">Creates an independently owned daemon client.</param>
    internal ConnectionService(ConnectionProfileStore profiles, Func<DaemonClient> createClient)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        _profiles = profiles;
        _createClient = createClient;
    }

    /// <summary>
    /// Gets a value indicating whether connected is active.
    /// </summary>
    public bool IsConnected => _client is { IsConnected: true } client && IsNodeConnected(client.NodeName);

    /// <summary>
    /// Gets or sets the node Name.
    /// </summary>
    public string NodeName => IsConnected ? _client!.NodeName : string.Empty;

    /// <summary>
    /// Gets or sets the fingerprint.
    /// </summary>
    public string Fingerprint => IsConnected ? _client!.NodeFingerprint : string.Empty;

    /// <summary>
    /// Gets or sets the active Identity.
    /// </summary>
    public DaemonInfoResponse? ActiveIdentity =>
        IsConnected ? _identities.GetValueOrDefault(_client!.NodeName) : null;

    /// <summary>
    /// Gets or sets the active Profile.
    /// </summary>
    public ConnectionProfileModel? ActiveProfile { get; private set; }

    /// <summary>
    /// Gets or sets the connected Node Names.
    /// </summary>
    public IReadOnlyList<string> ConnectedNodeNames => HasCurrentScope ? [.. _clients.Keys.Where(IsNodeConnected)] : [];

    /// <summary>
    /// Raised when connection Changed occurs.
    /// </summary>
    public event EventHandler? ConnectionChanged;

    /// <summary>
    /// Determines whether node Connected.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    public bool IsNodeConnected(string nodeName)
    {
        if (!HasCurrentScope || string.IsNullOrWhiteSpace(nodeName))
        {
            return false;
        }

        var name = nodeName.Trim();
        return _clients.TryGetValue(name, out var client) && client.IsConnected &&
               _nodeProfiles.TryGetValue(name, out var establishedProfile) &&
               establishedProfile == _profiles.Find(name);
    }

    /// <inheritdoc />
    public ConnectionProfileModel? ConnectedProfile(string nodeName)
    {
        return IsNodeConnected(nodeName) ? _nodeProfiles.GetValueOrDefault(nodeName.Trim()) : null;
    }

    /// <summary>
    /// Performs connect Async.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="passphrase">The transient SSH private key passphrase.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Identity Response&gt;.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    public async Task<DaemonInfoResponse> ConnectAsync(
        ConnectionProfileModel profile,
        string? passphrase,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);

        cancellationToken.ThrowIfCancellationRequested();
        var scope = _profiles.StorePath;
        profile = ReadLocalProfile(profile, passphrase is not null);
        if (_connectionScope is not null && !HasCurrentScope)
        {
            await DisconnectAsync();
        }

        var epoch = Volatile.Read(ref _connectionEpoch);
        VerifyConnectionScope(scope, epoch);
        var nodeName = profile.NodeName;
        if (nodeName.Length == 0)
        {
            throw new ArgumentException("Node name must not be blank.", nameof(profile));
        }

        if (_clients.TryGetValue(nodeName, out var existing))
        {
            _clients.Remove(nodeName);
            _nodeProfiles.Remove(nodeName);
            _identities.Remove(nodeName);
            _unsupportedEndpoints.Remove(nodeName);
            if (ReferenceEquals(_client, existing))
            {
                _client = null;
                ActiveProfile = null;
            }

            await existing.DisposeAsync();
        }

        var client = _createClient();
        try
        {
            var identityResponse = await client.ConnectAsync(ToClientProfile(profile), passphrase, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            VerifyConnectionScope(scope, epoch);
            VerifyUnlockTarget(profile, passphrase is not null);
            _connectionScope = scope;
            _clients[nodeName] = client;
            _nodeProfiles[nodeName] = profile;
            _identities[nodeName] = identityResponse;
            _unsupportedEndpoints.Remove(nodeName);
            _client = client;
            ActiveProfile = profile;
            RaiseConnectionChanged();
            return identityResponse;
        }
        catch
        {
            await client.DisposeAsync();
            if (_clients.Count == 0)
            {
                _client = null;
                ActiveProfile = null;
            }
            RaiseConnectionChanged();
            throw;
        }
    }

    /// <summary>
    /// Performs test Async.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="passphrase">The transient SSH private key passphrase.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Identity Response&gt;.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public async Task<DaemonInfoResponse> TestAsync(
        ConnectionProfileModel profile,
        string? passphrase,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);

        cancellationToken.ThrowIfCancellationRequested();
        var scope = _profiles.StorePath;
        profile = ReadLocalProfile(profile, passphrase is not null);
        var epoch = Volatile.Read(ref _connectionEpoch);
        VerifyConnectionScope(scope, epoch);
        var client = _createClient();
        try
        {
            var identityResponse = await client.ConnectAsync(ToClientProfile(profile), passphrase, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            VerifyConnectionScope(scope, epoch);
            VerifyUnlockTarget(profile, passphrase is not null);
            return identityResponse;
        }
        finally
        {
            await client.DisposeAsync();
        }
    }

    /// <summary>
    /// Performs disconnect Async.
    /// </summary>
    /// <returns>The task.</returns>
    public async Task DisconnectAsync()
    {
        Interlocked.Increment(ref _connectionEpoch);
        _connectionScope = null;
        var clients = _clients.Values.ToList();
        _clients.Clear();
        _nodeProfiles.Clear();
        _identities.Clear();
        _unsupportedEndpoints.Clear();
        _client = null;
        ActiveProfile = null;
        foreach (var client in clients)
        {
            await client.DisposeAsync();
        }

        RaiseConnectionChanged();
    }

    /// <summary>
    /// Performs disconnect Async.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <returns>The task.</returns>
    public async Task DisconnectAsync(string nodeName)
    {
        if (string.IsNullOrWhiteSpace(nodeName))
        {
            return;
        }

        var key = nodeName.Trim();
        if (!_clients.TryGetValue(key, out var client))
        {
            return;
        }

        _clients.Remove(key);
        _nodeProfiles.Remove(key);
        _identities.Remove(key);
        _unsupportedEndpoints.Remove(key);
        var wasActive = ReferenceEquals(_client, client);
        if (wasActive)
        {
            _client = null;
            ActiveProfile = null;
        }

        await client.DisposeAsync();

        RaiseConnectionChanged();
    }

    /// <summary>
    /// Sets the active Node.
    /// </summary>
    /// <param name="nodeName">The optional node Name.</param>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    public void SetActiveNode(string? nodeName)
    {
        if (string.IsNullOrWhiteSpace(nodeName))
        {
            if (_client is null && ActiveProfile is null)
            {
                return;
            }

            _client = null;
            ActiveProfile = null;
            RaiseConnectionChanged();
            return;
        }

        var key = nodeName.Trim();
        if (!IsNodeConnected(key) || !_clients.TryGetValue(key, out var client))
        {
            throw new ArgumentException($"The node '{key}' is not connected.", nameof(nodeName));
        }

        if (ReferenceEquals(_client, client))
        {
            return;
        }

        _client = client;
        ActiveProfile = _nodeProfiles.GetValueOrDefault(key);
        RaiseConnectionChanged();
    }

    /// <summary>
    /// Gets the state Async.
    /// </summary>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; State Snapshot&gt;.</returns>
    public async Task<StateSnapshot> GetStateAsync(CancellationToken cancellationToken)
    {
        var connection = CaptureOperationConnection();
        var response = await connection.Client.GetStateAsync(cancellationToken).ConfigureAwait(false);
        RememberPending(connection.Target, response.State.Pending);
        return response.State;
    }

    /// <summary>
    /// Gets the state Async.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; State Snapshot&gt;.</returns>
    public async Task<StateSnapshot> GetStateAsync(string nodeName, CancellationToken cancellationToken)
    {
        var connection = CaptureOperationConnection(nodeName);
        var response = await connection.Client.GetStateAsync(cancellationToken).ConfigureAwait(false);
        RememberPending(connection.Target, response.State.Pending);
        return response.State;
    }

    /// <summary>
    /// Performs plan Async.
    /// </summary>
    /// <param name="manifest">The manifest.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Plan Result&gt;.</returns>
    public async Task<PlanResult> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken)
    {
        var response = await RequireClient(manifest.NodeName).PlanAsync(manifest, cancellationToken).ConfigureAwait(false);
        return response.Plan;
    }

    /// <summary>
    /// Performs plan Async.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <param name="manifest">The manifest.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Plan Result&gt;.</returns>
    public async Task<PlanResult> PlanAsync(
        string nodeName,
        ApplyManifest manifest,
        CancellationToken cancellationToken)
    {
        var response = await RequireClient(nodeName).PlanAsync(manifest, cancellationToken).ConfigureAwait(false);
        return response.Plan;
    }

    /// <summary>
    /// Validates the async.
    /// </summary>
    /// <param name="manifest">The manifest.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Validate Response&gt;.</returns>
    public Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
    {
        return RequireClient(manifest.NodeName).ValidateAsync(manifest, cancellationToken);
    }

    /// <summary>
    /// Validates the async.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <param name="manifest">The manifest.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Validate Response&gt;.</returns>
    public Task<ValidateResponse> ValidateAsync(
        string nodeName,
        ApplyManifest manifest,
        CancellationToken cancellationToken)
    {
        return RequireClient(nodeName).ValidateAsync(manifest, cancellationToken);
    }

    /// <summary>
    /// Applies the async.
    /// </summary>
    /// <param name="manifest">The manifest.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
    public async Task<OperationSnapshot> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var connection = CaptureOperationConnection(manifest.NodeName);
        var response = await TrackWriteAsync(connection, Guid.NewGuid().ToString("N"), "apply",
            static result => result.Operation,
            (client, id) => client.ApplyAsync(manifest, id, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return response.Operation;
    }

    /// <summary>
    /// Applies the async.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <param name="manifest">The manifest.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
    public async Task<OperationSnapshot> ApplyAsync(
        string nodeName,
        ApplyManifest manifest,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(nodeName, manifest.NodeName, StringComparison.Ordinal))
        {
            throw new DaemonClientException("node_mismatch", "The selected node does not match the apply manifest.");
        }

        return await ApplyAsync(manifest, cancellationToken);
    }

    /// <summary>
    /// Performs confirm Async.
    /// </summary>
    /// <param name="operationId">The operation Id.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
    public async Task<OperationSnapshot> ConfirmAsync(string operationId, CancellationToken cancellationToken)
    {
        var (connection, record) = ResolvePendingOperation(operationId);
        var response = await TrackWriteAsync(connection, operationId, "confirm", static result => result.Operation,
            (client, id) => client.ConfirmAsync(id, cancellationToken), cancellationToken, record)
            .ConfigureAwait(false);
        return response.Operation;
    }

    /// <summary>
    /// Performs rollback Async.
    /// </summary>
    /// <param name="operationId">The operation Id.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
    public async Task<OperationSnapshot> RollbackAsync(string operationId, CancellationToken cancellationToken)
    {
        var (connection, record) = ResolvePendingOperation(operationId);
        var response = await TrackWriteAsync(connection, operationId, "rollback", static result => result.Operation,
            (client, id) => client.RollbackAsync(id, cancellationToken), cancellationToken, record)
            .ConfigureAwait(false);
        return response.Operation;
    }

    /// <summary>
    /// Gets the bird Status Async.
    /// </summary>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The BIRD status response, including any snapshot metadata.</returns>
    public Task<BirdStatusResponse> GetBirdStatusAsync(CancellationToken cancellationToken)
    {
        return RequireClient().GetBirdStatusAsync(cancellationToken);
    }

    /// <summary>
    /// Gets the bird Protocols Async.
    /// </summary>
    /// <param name="includeAll">Whether include All should be applied.</param>
    /// <param name="protocolName">The optional protocol Name.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The BIRD protocol response, including any snapshot metadata.</returns>
    public Task<BirdProtocolsResponse> GetBirdProtocolsAsync(
        bool includeAll,
        string? protocolName,
        CancellationToken cancellationToken)
    {
        return RequireClient().GetBirdProtocolsAsync(includeAll, protocolName, cancellationToken);
    }

    /// <summary>
    /// Gets the history Async.
    /// </summary>
    /// <param name="limit">The limit.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; I Read Only List&lt; History Entry&gt;&gt;.</returns>
    public async Task<IReadOnlyList<HistoryEntry>> GetHistoryAsync(int limit, CancellationToken cancellationToken)
    {
        var response = await RequireClient().GetHistoryAsync(limit, cancellationToken).ConfigureAwait(false);
        return response.Entries;
    }

    /// <summary>
    /// Gets the health Async.
    /// </summary>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; Health Response&gt;.</returns>
    public Task<HealthResponse> GetHealthAsync(CancellationToken cancellationToken)
    {
        return RequireClient().GetHealthAsync(cancellationToken);
    }

    /// <summary>
    /// Gets the network State Async.
    /// </summary>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; Network State Response&gt;.</returns>
    public Task<NetworkStateResponse> GetNetworkStateAsync(CancellationToken cancellationToken)
    {
        return TrackSupportAsync(
            DaemonEndpoints.NetworkState,
            client => client.GetNetworkStateAsync(cancellationToken));
    }

    /// <summary>
    /// Gets the bird Routes Async.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; Bird Routes Response&gt;.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public Task<BirdRoutesResponse> GetBirdRoutesAsync(
        BirdRoutesRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return TrackSupportAsync(
            DaemonEndpoints.BirdRoutes,
            client => client.GetBirdRoutesAsync(request, cancellationToken));
    }

    /// <summary>
    /// Gets the bird Raw Async.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; Bird Raw Response&gt;.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public Task<BirdRawResponse> GetBirdRawAsync(BirdRawRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return TrackSupportAsync(
            DaemonEndpoints.BirdRaw,
            client => client.GetBirdRawAsync(request, cancellationToken));
    }

    /// <summary>
    /// Gets the bird Config Async.
    /// </summary>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; Generated Bird Conf Response&gt;.</returns>
    public Task<GeneratedBirdConfResponse> GetBirdConfigAsync(CancellationToken cancellationToken)
    {
        return TrackSupportAsync(
            DaemonEndpoints.BirdConfig,
            client => client.GetBirdConfigAsync(cancellationToken));
    }

    /// <summary>
    /// Gets the audit Async.
    /// </summary>
    /// <param name="month">The optional month.</param>
    /// <param name="limit">The limit.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; Audit Response&gt;.</returns>
    public Task<AuditResponse> GetAuditAsync(string? month, int limit, CancellationToken cancellationToken)
    {
        return TrackSupportAsync(
            DaemonEndpoints.Audit,
            client => client.GetAuditAsync(month, limit, cancellationToken));
    }

    /// <summary>
    /// Gets the operation Async.
    /// </summary>
    /// <param name="operationId">The operation Id.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; Operation Snapshot&gt;.</returns>
    public async Task<OperationSnapshot> GetOperationAsync(
        string operationId,
        CancellationToken cancellationToken)
    {
        var connection = CaptureOperationConnection();
        var record = _trackedStore.Find(connection.Target, operationId);
        if (record is not null)
        {
            return await QueryTrackedOperationAsync(record, cancellationToken).ConfigureAwait(false);
        }

        if (_trackedStore.List(connection.Target.ProjectScope).Any(record => record.OperationId == operationId))
        {
            throw TargetChanged();
        }

        var response = await TrackSupportAsync(DaemonEndpoints.Operations,
            client => client.GetOperationAsync(operationId, cancellationToken), connection.Client).ConfigureAwait(false);
        return response.Operation;
    }

    /// <summary>
    /// Gets the generations Async.
    /// </summary>
    /// <param name="limit">The limit.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; I Read Only List&lt; Generation Summary&gt;&gt;.</returns>
    public async Task<IReadOnlyList<GenerationSummary>> GetGenerationsAsync(
        int limit,
        CancellationToken cancellationToken)
    {
        var response = await TrackSupportAsync(
                DaemonEndpoints.Generations,
                client => client.GetGenerationsAsync(limit, cancellationToken))
            .ConfigureAwait(false);
        return response.Generations;
    }

    /// <summary>
    /// Gets the generation Async.
    /// </summary>
    /// <param name="generation">The generation.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; Generation Record&gt;.</returns>
    public Task<GenerationRecord> GetGenerationAsync(long generation, CancellationToken cancellationToken)
    {
        return TrackSupportAsync(
            DaemonEndpoints.GenerationContent,
            client => client.GetGenerationAsync(generation, cancellationToken));
    }

    /// <summary>
    /// Gets the files Async.
    /// </summary>
    /// <param name="hashes">The hashes.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; I Read Only Dictionary&lt;string, byte[]&gt;&gt;.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public async Task<IReadOnlyDictionary<string, byte[]>> GetFilesAsync(
        IReadOnlyList<string> hashes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(hashes);
        if (hashes.Count == 0)
        {
            return new Dictionary<string, byte[]>(StringComparer.Ordinal);
        }

        var response = await TrackSupportAsync(
                DaemonEndpoints.Files,
                client => client.GetFilesAsync(hashes, cancellationToken))
            .ConfigureAwait(false);
        return response.Blobs;
    }

    /// <summary>
    /// Determines whether supported.
    /// </summary>
    /// <param name="endpointKey">The endpoint Key.</param>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    public bool IsSupported(string endpointKey)
    {
        if (string.IsNullOrWhiteSpace(endpointKey))
        {
            return true;
        }

        return _client is null ||
               !_unsupportedEndpoints.TryGetValue(_client.NodeName, out var unsupported) ||
               !unsupported.Contains(endpointKey);
    }

    /// <summary>
    /// Performs reconcile Async.
    /// </summary>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Reconcile Response&gt;.</returns>
    public async Task<ReconcileResponse> ReconcileAsync(CancellationToken cancellationToken)
    {
        var connection = CaptureOperationConnection();
        return await TrackSupportAsync(DaemonEndpoints.Reconcile,
            client => TrackWriteAsync(connection, Guid.NewGuid().ToString("N"), "reconcile",
                static result => result.Operation,
                (_, id) => client.ReconcileAsync(id, cancellationToken), cancellationToken),
            connection.Client).ConfigureAwait(false);
    }

    /// <summary>
    /// Performs rollback To Generation Async.
    /// </summary>
    /// <param name="generation">The generation.</param>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The task&lt; Operation Snapshot&gt;.</returns>
    public async Task<OperationSnapshot> RollbackToGenerationAsync(
        long generation,
        CancellationToken cancellationToken)
    {
        var connection = CaptureOperationConnection();
        var response = await TrackWriteAsync(connection, Guid.NewGuid().ToString("N"), "generation-rollback",
            static result => result.Operation,
            (client, id) => client.RollbackToGenerationAsync(generation, id, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        return response.Operation;
    }

    /// <summary>
    /// Gets the diagnostics Async.
    /// </summary>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; Diagnostics Response&gt;.</returns>
    public Task<DiagnosticsResponse> GetDiagnosticsAsync(CancellationToken cancellationToken)
    {
        return TrackSupportAsync(
            DaemonEndpoints.Diagnostics,
            client => client.GetDiagnosticsAsync(cancellationToken));
    }

    /// <summary>
    /// Gets the daemon Config Async.
    /// </summary>
    /// <param name="cancellationToken">The cancellation Token.</param>
    /// <returns>The resulting task&lt; Daemon Config View&gt;.</returns>
    public Task<DaemonConfigView> GetDaemonConfigAsync(CancellationToken cancellationToken)
    {
        return TrackSupportAsync(
            DaemonEndpoints.DaemonConfig,
            client => client.GetDaemonConfigAsync(cancellationToken));
    }

    /// <summary>
    /// Releases the resources used by the object.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Interlocked.Increment(ref _connectionEpoch);
        _connectionScope = null;
        var clients = _clients.Values.ToList();
        _clients.Clear();
        _nodeProfiles.Clear();
        _identities.Clear();
        _unsupportedEndpoints.Clear();
        _client = null;
        ActiveProfile = null;
        foreach (var client in clients)
        {
            client.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    /// <summary>
    /// Runs a node-scoped read against the active client and remembers endpoints the daemon
    /// reports as <c>not_implemented</c>, so a page can switch to an "upgrade the daemon" state
    /// instead of retrying on every refresh.
    /// </summary>
    private async Task<T> TrackSupportAsync<T>(
        string endpointKey,
        Func<DaemonClient, Task<T>> call,
        DaemonClient? capturedClient = null)
    {
        var client = capturedClient ?? RequireClient();
        var unsupported = GetUnsupportedEndpoints(client.NodeName);
        if (unsupported.Contains(endpointKey))
        {
            throw new DaemonClientException(
                "not_implemented",
                $"The daemon does not implement /v2/{endpointKey}.");
        }

        try
        {
            return await call(client).ConfigureAwait(false);
        }
        catch (DaemonClientException exception)
            when (string.Equals(exception.Code, "not_implemented", StringComparison.Ordinal))
        {
            unsupported.Add(endpointKey);
            throw;
        }
    }

    /// <summary>
    /// Gets the unsupported Endpoints.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <returns>The resulting hash Set&lt;string&gt;.</returns>
    private HashSet<string> GetUnsupportedEndpoints(string nodeName)
    {
        if (!_unsupportedEndpoints.TryGetValue(nodeName, out var set))
        {
            set = new HashSet<string>(StringComparer.Ordinal);
            _unsupportedEndpoints[nodeName] = set;
        }

        return set;
    }

    /// <summary>
    /// Performs require Client.
    /// </summary>
    /// <returns>The daemon Client.</returns>
    private DaemonClient RequireClient()
    {
        return IsConnected ? _client! : throw new DaemonClientException("not_connected", "The client is not connected.");
    }

    /// <summary>
    /// Performs require Client.
    /// </summary>
    /// <param name="nodeName">The node Name.</param>
    /// <returns>The daemon Client.</returns>
    private DaemonClient RequireClient(string nodeName)
    {
        var key = nodeName?.Trim() ?? string.Empty;
        return IsNodeConnected(key) && _clients.TryGetValue(key, out var client)
            ? client
            : throw new DaemonClientException("not_connected", $"The node '{key}' is not connected.");
    }

    /// <summary>
    /// Retrieves an independently configured local profile for this project and node.
    /// </summary>
    /// <param name="requested">The selected node and its original profile.</param>
    /// <param name="unlocking">Whether the connection is using a prompt response.</param>
    /// <returns>The locally enrolled SSH profile.</returns>
    /// <exception cref="DaemonClientException">The profile is missing or has changed since the prompt.</exception>
    private ConnectionProfileModel ReadLocalProfile(ConnectionProfileModel requested, bool unlocking)
    {
        var enrolled = _profiles.Find(requested.NodeName) ??
            throw new DaemonClientException("ssh_profile_required", "No local SSH profile exists for this project node.");
        if (unlocking && enrolled != requested)
        {
            throw new DaemonClientException("ssh_profile_changed", "The local SSH profile changed during the passphrase prompt.");
        }

        return enrolled;
    }

    /// <summary>Checks the enrolled profile again before retaining an unlocked session.</summary>
    /// <param name="profile">The profile used for authentication.</param>
    /// <param name="unlocking">Whether a transient passphrase was supplied.</param>
    /// <exception cref="DaemonClientException">The local enrollment changed during the connection.</exception>
    private void VerifyUnlockTarget(ConnectionProfileModel profile, bool unlocking)
    {
        if (unlocking)
        {
            _ = ReadLocalProfile(profile, unlocking);
        }
    }

    /// <summary>
    /// Prevents a completed handshake from being retained by a different local project.
    /// </summary>
    /// <param name="scope">The local profile storage path captured before connection.</param>
    /// <param name="epoch">The disconnection counter captured before connection.</param>
    /// <exception cref="DaemonClientException">The project changed during the connection attempt.</exception>
    private void VerifyConnectionScope(string scope, long epoch)
    {
        if (epoch != Volatile.Read(ref _connectionEpoch) ||
            !string.Equals(scope, _profiles.StorePath, StringComparison.Ordinal))
        {
            throw new DaemonClientException("project_changed", "The project changed during the SSH connection attempt.");
        }
    }

    /// <summary>
    /// Raises the connection Changed event.
    /// </summary>
    private void RaiseConnectionChanged()
    {
        ConnectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Performs to Client Profile.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <returns>The client Connection Profile.</returns>
    private static ClientConnectionProfile ToClientProfile(ConnectionProfileModel profile)
    {
        return new ClientConnectionProfile
        {
            NodeName = profile.NodeName.Trim(),
            SshHost = profile.SshHost.Trim(),
            SshUser = profile.SshUser.Trim(),
            SshPort = profile.SshPort,
            SshHostKeyFingerprint = profile.SshHostKeyFingerprint.Trim(),
            SshIdentityFile = NullIfBlank(profile.SshPrivateKeyPath),
            SshAgentKeyFingerprint = NullIfBlank(profile.SshAgentKeyFingerprint)
        };
    }

    /// <summary>
    /// Performs null If Blank.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    /// <returns>The resulting string, or `null` when unavailable.</returns>
    private static string? NullIfBlank(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
