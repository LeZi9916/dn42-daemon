using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Client;

/// <summary>Calls the daemon's HTTP API over authenticated private SSH command channels.</summary>
public sealed class DaemonClient : IAsyncDisposable, IBatchNodeClient
{
    /// <summary>The private HTTP authority. It is never resolved or opened on a network socket.</summary>
    private static readonly Uri s_apiOrigin = new("http://dn42-api.invalid/");

    /// <summary>The timeout for API reads and other short operations.</summary>
    private static readonly TimeSpan s_requestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The timeout for requests with a known operation identifier.</summary>
    private static readonly TimeSpan s_operationTimeout = TimeSpan.FromMinutes(3);

    /// <summary>Identifies the attempt associated with an HTTP request inside the transport.</summary>
    private static readonly HttpRequestOptionsKey<DispatchState> s_dispatch = new("Dn42Daemon.Dispatch");

    /// <summary>The factory creating an authenticated SSH transport.</summary>
    private readonly Func<ClientConnectionProfile, string?, CancellationToken, Task<ISshApiConnection>> _connect;

    /// <summary>Serializes changes to the connection and its ownership.</summary>
    private readonly SemaphoreSlim _lifecycle = new(1, 1);

    /// <summary>The verified connection used for daemon operations.</summary>
    private ActiveConnection? _connection;

    /// <summary>Indicates that the owner disposed the client.</summary>
    private bool _disposed;

    /// <summary>Initializes a daemon client using the bundled SSH.NET transport.</summary>
    public DaemonClient() : this(SshApiConnection.ConnectAsync)
    {
    }

    /// <summary>Initializes a daemon client with a transport factory.</summary>
    /// <param name="connect">The factory responsible for provisioning authenticated SSH transport.</param>
    internal DaemonClient(Func<ClientConnectionProfile, string?, CancellationToken, Task<ISshApiConnection>> connect)
    {
        _connect = connect;
    }

    /// <summary>Gets whether a verified SSH connection is available.</summary>
    public bool IsConnected
    {
        get
        {
            return Volatile.Read(ref _connection)?.Ssh.IsConnected == true;
        }
    }

    /// <inheritdoc/>
    public string NodeName
    {
        get
        {
            return Volatile.Read(ref _connection)?.Info.NodeName ?? string.Empty;
        }
    }

    /// <summary>Gets the locally pinned and verified SSH host key fingerprint.</summary>
    public string NodeFingerprint
    {
        get
        {
            return Volatile.Read(ref _connection)?.HostFingerprint ?? string.Empty;
        }
    }

    /// <summary>Connects to the configured SSH host and verifies the daemon identity and API version.</summary>
    /// <param name="profile">The locally configured endpoint, host key pin, and client credential.</param>
    /// <param name="passphrase">The transient passphrase for the selected local private key file.</param>
    /// <param name="cancellationToken">The token used to cancel connecting.</param>
    /// <returns>The identity and operation role reported by the verified daemon.</returns>
    /// <exception cref="ArgumentNullException">The profile is null.</exception>
    /// <exception cref="ObjectDisposedException">The client has been disposed.</exception>
    /// <exception cref="DaemonClientException">The profile, SSH authentication, or daemon API is invalid.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled connecting.</exception>
    public async Task<DaemonInfoResponse> ConnectAsync(
        ClientConnectionProfile profile,
        string? passphrase,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ValidateProfile(profile);

        await _lifecycle.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            DropConnection();
            var ssh = await _connect(profile, passphrase, cancellationToken).ConfigureAwait(false);
            var http = CreateHttpClient(ssh);
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, "/v2/info");
                var info = await SendHttpAsync<DaemonInfoResponse>(http, request, cancellationToken).ConfigureAwait(false);
                if (info.ProtocolVersion != SshApiProtocol.Version)
                {
                    throw new DaemonClientException("protocol_mismatch", "The daemon does not support the required SSH API protocol.");
                }

                if (!string.Equals(info.NodeName, profile.NodeName, StringComparison.Ordinal))
                {
                    throw new DaemonClientException("node_mismatch", "The daemon node name does not match the local connection profile.");
                }

                if (string.IsNullOrWhiteSpace(info.Actor) || !Enum.IsDefined(info.Role))
                {
                    throw new DaemonClientException("invalid_response", "The daemon returned invalid account information.");
                }

                Volatile.Write(ref _connection, new ActiveConnection(ssh, http, info, profile.SshHostKeyFingerprint));
                return info;
            }
            catch
            {
                http.Dispose();
                ssh.Dispose();
                throw;
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Closes the private HTTP channels and the underlying SSH connection.</summary>
    /// <returns>A task that completes when the connection is released.</returns>
    public async Task DisconnectAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            DropConnection();
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Reads the liveness response over the verified SSH connection.</summary>
    /// <param name="cancellationToken">The token used to cancel the request.</param>
    /// <returns>The daemon health response.</returns>
    /// <exception cref="DaemonClientException">The connection or daemon response is invalid.</exception>
    /// <exception cref="HttpRequestException">The HTTP request failed.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled the request.</exception>
    public async Task<HealthResponse> GetHealthAsync(CancellationToken cancellationToken)
    {
        var connection = RequireConnection();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/v2/health");
        return await SendHttpAsync<HealthResponse>(connection.Http, request, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the current configuration state from the connected daemon.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the daemon state response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<StateResponse> GetStateAsync(CancellationToken cancellationToken)
    {
        return SendAsync<StateRequest, StateResponse>("/v2/state", new StateRequest(), cancellationToken);
    }

    /// <summary>
    /// Computes the changes a manifest would make without applying them.
    /// </summary>
    /// <param name="manifest">The manifest to plan.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the computed plan.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<PlanResponse> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken)
    {
        var planningManifest = WithoutSecretValues(manifest);
        return SendAsync<PlanRequest, PlanResponse>(
            "/v2/plan",
            new PlanRequest { Manifest = planningManifest },
            cancellationToken,
            expectedNode: planningManifest.NodeName);
    }

    /// <summary>
    /// Validates a manifest against the daemon's current configuration.
    /// </summary>
    /// <param name="manifest">The manifest to validate.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the validation result.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
    {
        var planningManifest = WithoutSecretValues(manifest);
        return SendAsync<ValidateRequest, ValidateResponse>(
            "/v2/validate",
            new ValidateRequest { Manifest = planningManifest },
            cancellationToken,
            expectedNode: planningManifest.NodeName);
    }

    /// <summary>
    /// Applies a manifest to the daemon configuration.
    /// </summary>
    /// <param name="manifest">The manifest to apply.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the apply operation details.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<ApplyResponse> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken)
    {
        return ApplyAsync(manifest, Guid.NewGuid().ToString("N"), cancellationToken);
    }

    /// <summary>Applies a manifest using an operation identifier selected before transmission.</summary>
    /// <param name="manifest">The desired state to apply.</param>
    /// <param name="operationId">The canonical lowercase GUID for this attempt.</param>
    /// <param name="cancellationToken">The token used to cancel the request.</param>
    /// <returns>The recorded operation snapshot.</returns>
    /// <exception cref="ArgumentException">The operation identifier is invalid.</exception>
    /// <exception cref="DaemonClientException">The server rejected the request or the operation outcome could not be determined.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled before the request was sent.</exception>
    public async Task<ApplyResponse> ApplyAsync(ApplyManifest manifest, string operationId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ValidateOperationId(operationId);

        var response = await SendAsync<ApplyRequest, ApplyResponse>(
            "/v2/apply",
            new ApplyRequest { Manifest = manifest, OperationId = operationId },
            cancellationToken,
            operationId,
            manifest.NodeName).ConfigureAwait(false);
        VerifyWriteResponse(response.Operation, operationId);
        return response;
    }

    /// <summary>
    /// Retrieves a previously recorded apply operation by its identifier.
    /// </summary>
    /// <param name="operationId">The identifier of the operation to retrieve.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the operation details.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public async Task<OperationResponse> GetOperationAsync(string operationId, CancellationToken cancellationToken)
    {
        var response = await SendAsync<OperationRequest, OperationResponse>(
            "/v2/operations/get",
            new OperationRequest { OperationId = operationId },
            cancellationToken).ConfigureAwait(false);
        if (!string.Equals(response.Operation?.Id, operationId, StringComparison.Ordinal))
        {
            throw new DaemonClientException("invalid_response", "The daemon returned a different operation.");
        }

        return response;
    }

    /// <summary>
    /// Confirms a pending two-phase apply operation.
    /// </summary>
    /// <param name="operationId">The identifier of the operation to confirm.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the confirmed operation details.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public async Task<OperationResponse> ConfirmAsync(string operationId, CancellationToken cancellationToken)
    {
        var response = await SendAsync<ConfirmRequest, OperationResponse>(
            "/v2/apply/confirm",
            new ConfirmRequest { OperationId = operationId },
            cancellationToken,
            operationId).ConfigureAwait(false);
        VerifyWriteResponse(response.Operation, operationId);
        return response;
    }

    /// <summary>
    /// Rolls back a pending apply operation.
    /// </summary>
    /// <param name="operationId">The identifier of the operation to roll back.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the rollback result.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public async Task<RollbackResponse> RollbackAsync(string operationId, CancellationToken cancellationToken)
    {
        var response = await SendAsync<RollbackRequest, RollbackResponse>(
            "/v2/apply/rollback",
            new RollbackRequest { OperationId = operationId },
            cancellationToken,
            operationId).ConfigureAwait(false);
        VerifyWriteResponse(response.Operation, operationId);
        return response;
    }

    /// <summary>
    /// Reads the most recent audit history entries.
    /// </summary>
    /// <param name="limit">The maximum number of entries to return.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the history response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<HistoryResponse> GetHistoryAsync(int limit, CancellationToken cancellationToken)
    {
        return SendAsync<HistoryRequest, HistoryResponse>("/v2/history", new HistoryRequest { Limit = limit }, cancellationToken);
    }

    /// <summary>
    /// Reads the current status of the Bird routing daemon.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the Bird status response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<BirdStatusResponse> GetBirdStatusAsync(CancellationToken cancellationToken)
    {
        return SendAsync<BirdStatusRequest, BirdStatusResponse>(
            "/v2/bird/status", new BirdStatusRequest(), cancellationToken, detailsHeader: SshApiProtocol.BirdDetailsHeader);
    }

    /// <summary>
    /// Reads the Bird configuration currently generated on the daemon.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the generated configuration response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<GeneratedBirdConfResponse> GetBirdConfigAsync(CancellationToken cancellationToken)
    {
        return SendAsync<BirdStatusRequest, GeneratedBirdConfResponse>(
            "/v2/bird/config",
            new BirdStatusRequest(),
            cancellationToken);
    }

    /// <summary>
    /// Reads the node's interface inventory and available tunnel details.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the network state response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<NetworkStateResponse> GetNetworkStateAsync(CancellationToken cancellationToken)
    {
        return SendAsync<StateRequest, NetworkStateResponse>(
            "/v2/network/state",
            new StateRequest(),
            cancellationToken,
            detailsHeader: SshApiProtocol.NetworkDetailsHeader,
            additionalDetailsHeader: SshApiProtocol.NetworkWireGuardDetailsHeader);
    }

    /// <summary>
    /// Fetches file contents from the daemon by their content hashes.
    /// </summary>
    /// <param name="hashes">The content hashes of the files to fetch.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the requested files.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="hashes"/> is null.</exception>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<FilesResponse> GetFilesAsync(
        IReadOnlyList<string> hashes,
        CancellationToken cancellationToken)
    {
        return SendAsync<FilesRequest, FilesResponse>(
            "/v2/files",
            new FilesRequest { Hashes = [.. hashes] },
            cancellationToken);
    }

    /// <summary>
    /// Reads audit log entries, optionally filtered by month.
    /// </summary>
    /// <param name="month">An optional month filter in <c>yyyy-MM</c> form.</param>
    /// <param name="limit">The maximum number of entries to return.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the audit response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<AuditResponse> GetAuditAsync(
        string? month,
        int limit,
        CancellationToken cancellationToken)
    {
        return SendAsync<AuditRequest, AuditResponse>(
            "/v2/audit",
            new AuditRequest { Month = month, Limit = limit },
            cancellationToken);
    }

    /// <summary>
    /// Rolls the daemon configuration back to a specific generation.
    /// </summary>
    /// <param name="generation">The generation number to roll back to.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the rollback operation details.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<OperationResponse> RollbackToGenerationAsync(
        long generation,
        CancellationToken cancellationToken)
    {
        return RollbackToGenerationAsync(generation, Guid.NewGuid().ToString("N"), cancellationToken);
    }

    /// <summary>Restores a generation using a stable identifier supplied by the caller.</summary>
    /// <param name="generation">The generation to restore.</param>
    /// <param name="operationId">The operation identifier selected before dispatch.</param>
    /// <param name="cancellationToken">The token that cancels the request.</param>
    /// <returns>The daemon's recorded rollback operation.</returns>
    /// <exception cref="ArgumentException">The operation identifier is invalid.</exception>
    /// <exception cref="DaemonClientException">The daemon rejected the request or the result is unknown.</exception>
    public async Task<OperationResponse> RollbackToGenerationAsync(
        long generation, string operationId, CancellationToken cancellationToken)
    {
        ValidateOperationId(operationId);
        var response = await SendAsync<RollbackRequest, OperationResponse>(
            "/v2/generations/rollback",
            new RollbackRequest { Generation = generation, OperationId = operationId },
            cancellationToken,
            operationId).ConfigureAwait(false);
        VerifyWriteResponse(response.Operation, operationId);
        return response;
    }

    /// <summary>
    /// Reads the Bird protocols reported by the daemon.
    /// </summary>
    /// <param name="includeAll">Whether to include protocols that are not currently active.</param>
    /// <param name="protocolName">An optional protocol name to filter the results.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the Bird protocols response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<BirdProtocolsResponse> GetBirdProtocolsAsync(
        bool includeAll,
        string? protocolName,
        CancellationToken cancellationToken)
    {
        return SendAsync<BirdProtocolsRequest, BirdProtocolsResponse>(
            "/v2/bird/protocols",
            new BirdProtocolsRequest { IncludeAll = includeAll, ProtocolName = protocolName },
            cancellationToken,
            detailsHeader: SshApiProtocol.BirdDetailsHeader);
    }

    /// <summary>
    /// Reads Bird routing tables using a caller-supplied request.
    /// </summary>
    /// <param name="request">The query parameters for the route lookup.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the Bird routes response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<BirdRoutesResponse> GetBirdRoutesAsync(
        BirdRoutesRequest request,
        CancellationToken cancellationToken)
    {
        return SendAsync<BirdRoutesRequest, BirdRoutesResponse>("/v2/bird/routes", request, cancellationToken);
    }

    /// <summary>
    /// Runs a raw Bird command using a caller-supplied request.
    /// </summary>
    /// <param name="request">The command and options to send to Bird.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the raw Bird response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<BirdRawResponse> GetBirdRawAsync(
        BirdRawRequest request,
        CancellationToken cancellationToken)
    {
        return SendAsync<BirdRawRequest, BirdRawResponse>(
            "/v2/bird/raw", request, cancellationToken, detailsHeader: SshApiProtocol.BirdDetailsHeader);
    }

    /// <summary>
    /// Asks the daemon to reconcile its configuration with the observed network state.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the reconciliation result.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<ReconcileResponse> ReconcileAsync(CancellationToken cancellationToken)
    {
        return ReconcileAsync(Guid.NewGuid().ToString("N"), cancellationToken);
    }

    /// <summary>Runs manual reconciliation using a stable identifier supplied by the caller.</summary>
    /// <param name="operationId">The operation identifier selected before dispatch.</param>
    /// <param name="cancellationToken">The token that cancels the request.</param>
    /// <returns>The reconciliation result and recorded operation.</returns>
    /// <exception cref="ArgumentException">The operation identifier is invalid.</exception>
    /// <exception cref="DaemonClientException">The daemon rejected the request or the result is unknown.</exception>
    public async Task<ReconcileResponse> ReconcileAsync(string operationId, CancellationToken cancellationToken)
    {
        ValidateOperationId(operationId);
        var response = await SendAsync<ReconcileRequest, ReconcileResponse>(
            "/v2/reconcile",
            new ReconcileRequest { OperationId = operationId },
            cancellationToken,
            operationId).ConfigureAwait(false);
        VerifyWriteResponse(response.Operation, operationId);
        return response;
    }

    /// <summary>
    /// Lists the most recent configuration generations.
    /// </summary>
    /// <param name="limit">The maximum number of generations to return.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the generations response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<GenerationsResponse> GetGenerationsAsync(int limit, CancellationToken cancellationToken)
    {
        return SendAsync<GenerationsRequest, GenerationsResponse>(
            "/v2/generations/list",
            new GenerationsRequest { Limit = limit },
            cancellationToken);
    }

    /// <summary>
    /// Reads a single configuration generation by number.
    /// </summary>
    /// <param name="generation">The generation number to retrieve.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the generation record.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<GenerationRecord> GetGenerationAsync(long generation, CancellationToken cancellationToken)
    {
        return SendAsync<GenerationRequest, GenerationRecord>(
            "/v2/generations/get",
            new GenerationRequest { Generation = generation },
            cancellationToken);
    }

    /// <summary>
    /// Reads diagnostic information collected by the daemon.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the diagnostics response.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<DiagnosticsResponse> GetDiagnosticsAsync(CancellationToken cancellationToken)
    {
        return SendAsync<EmptyRequest, DiagnosticsResponse>(
            "/v2/diagnostics",
            new EmptyRequest(),
            cancellationToken);
    }

    /// <summary>
    /// Reads the daemon's effective configuration view.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that resolves to the daemon configuration view.</returns>
    /// <exception cref="DaemonClientException">Thrown when the client is not connected or the daemon reports an error.</exception>
    /// <exception cref="HttpRequestException">Thrown when the HTTP request fails.</exception>
    /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
    public Task<DaemonConfigView> GetDaemonConfigAsync(CancellationToken cancellationToken)
    {
        return SendAsync<EmptyRequest, DaemonConfigView>(
            "/v2/daemon/config",
            new EmptyRequest(),
            cancellationToken,
            detailsHeader: SshApiProtocol.BirdDetailsHeader);
    }

    /// <summary>Closes the client and releases its transport.</summary>
    /// <returns>A task that completes after disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            _disposed = true;
            DropConnection();
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Checks that the SSH endpoint and exactly one credential were provisioned locally.</summary>
    /// <param name="profile">The settings selected by the caller.</param>
    /// <exception cref="DaemonClientException">Required settings are missing or invalid.</exception>
    private static void ValidateProfile(ClientConnectionProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.NodeName) || string.IsNullOrWhiteSpace(profile.SshHost) ||
            string.IsNullOrWhiteSpace(profile.SshUser) || profile.SshPort is < 1 or > 65535)
        {
            throw new DaemonClientException("invalid_profile", "An SSH host, account, port and expected node name are required.");
        }

        _ = SshApiConnection.ParseFingerprint(profile.SshHostKeyFingerprint);
        var hasFile = !string.IsNullOrWhiteSpace(profile.SshIdentityFile);
        var hasAgent = !string.IsNullOrWhiteSpace(profile.SshAgentKeyFingerprint);
        if (hasFile == hasAgent)
        {
            throw new DaemonClientException("invalid_profile", "Select a single SSH private key file or agent identity.");
        }

        if (hasAgent)
        {
            _ = SshApiConnection.ParseFingerprint(profile.SshAgentKeyFingerprint!);
        }
    }

    /// <summary>Gets the published connection for a daemon API request.</summary>
    /// <returns>The verified connection.</returns>
    /// <exception cref="DaemonClientException">The daemon is disconnected.</exception>
    private ActiveConnection RequireConnection()
    {
        var connection = Volatile.Read(ref _connection);
        if (connection?.Ssh.IsConnected != true)
        {
            throw new DaemonClientException("not_connected", "The SSH client is not connected.");
        }

        return connection;
    }

    /// <summary>Clears and disposes the verified connection under the lifecycle lock.</summary>
    private void DropConnection()
    {
        var connection = Interlocked.Exchange(ref _connection, null);
        if (connection is not null)
        {
            connection.Http.Dispose();
            connection.Ssh.Dispose();
        }
    }

    /// <summary>Creates an HTTP client whose only connection path is the private SSH bridge.</summary>
    /// <param name="ssh">The authenticated transport for opening API channels.</param>
    /// <returns>An HTTP client that owns its handler.</returns>
    private static HttpClient CreateHttpClient(ISshApiConnection ssh)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            MaxResponseHeadersLength = 32,
            UseCookies = false,
            UseProxy = false,
            ConnectCallback = async (context, cancellationToken) =>
            {
                if (!string.Equals(context.DnsEndPoint.Host, s_apiOrigin.Host, StringComparison.Ordinal) ||
                    context.DnsEndPoint.Port != s_apiOrigin.Port ||
                    !context.InitialRequestMessage.Options.TryGetValue(s_dispatch, out var dispatch) ||
                    !dispatch.TryOpenChannel())
                {
                    throw new IOException("The SSH API request cannot be rerouted or retried.");
                }

                var stream = await ssh.OpenStreamAsync(cancellationToken).ConfigureAwait(false);
                dispatch.MarkWritable();
                return stream;
            }
        };

        return new HttpClient(handler)
        {
            BaseAddress = s_apiOrigin,
            Timeout = Timeout.InfiniteTimeSpan
        };
    }

    /// <summary>Sends a JSON request to the verified daemon.</summary>
    /// <typeparam name="TRequest">The operation request model.</typeparam>
    /// <typeparam name="TResponse">The expected operation response model.</typeparam>
    /// <param name="path">The daemon API path.</param>
    /// <param name="body">The request payload.</param>
    /// <param name="cancellationToken">The caller's cancellation token.</param>
    /// <param name="operationId">An operation identifier to surface if the outcome is uncertain.</param>
    /// <param name="expectedNode">The manifest target, when the operation sends a manifest.</param>
    /// <param name="detailsHeader">The header used to request extended response fields, if any.</param>
    /// <param name="additionalDetailsHeader">An additional header for newer extended response fields.</param>
    /// <returns>The daemon's operation response.</returns>
    /// <exception cref="DaemonClientException">The connected node differs from the manifest target or the request fails.</exception>
    private async Task<TResponse> SendAsync<TRequest, TResponse>(
        string path,
        TRequest body,
        CancellationToken cancellationToken,
        string? operationId = null,
        string? expectedNode = null,
        string? detailsHeader = null,
        string? additionalDetailsHeader = null)
    {
        var connection = RequireConnection();
        if (expectedNode is not null &&
            !string.Equals(expectedNode, connection.Info.NodeName, StringComparison.Ordinal))
        {
            throw new DaemonClientException("node_mismatch", "The manifest targets a different node.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = CreateJsonContent(body, GetTypeInfo<TRequest>())
        };
        if (detailsHeader is not null)
        {
            request.Headers.Add(detailsHeader, "1");
        }

        if (additionalDetailsHeader is not null)
        {
            request.Headers.Add(additionalDetailsHeader, "1");
        }

        return await SendHttpAsync<TResponse>(connection.Http, request, cancellationToken, operationId).ConfigureAwait(false);
    }

    /// <summary>Sends one HTTP request with fixed transport, deadlines, response bounds and request correlation.</summary>
    /// <typeparam name="T">The expected response model.</typeparam>
    /// <param name="http">The client bound to the authenticated SSH connection.</param>
    /// <param name="request">The request that will use a fresh exec channel.</param>
    /// <param name="cancellationToken">The caller's cancellation token.</param>
    /// <param name="operationId">The identifier to return for a write with an unknown outcome.</param>
    /// <returns>A verified and correlated JSON response.</returns>
    /// <exception cref="DaemonClientException">The request, response, or operation failed.</exception>
    /// <exception cref="HttpRequestException">The HTTP transport failed.</exception>
    /// <exception cref="OperationCanceledException">The request was canceled.</exception>
    private static async Task<T> SendHttpAsync<T>(
        HttpClient http,
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        string? operationId = null)
    {
        var dispatch = new DispatchState();
        request.Options.Set(s_dispatch, dispatch);
        request.Version = HttpVersion.Version11;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
        request.Headers.ConnectionClose = true;
        var requestId = Guid.NewGuid().ToString("N");
        request.Headers.Add(SshApiProtocol.RequestIdHeader, requestId);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(operationId is null ? s_requestTimeout : s_operationTimeout);
        var token = deadline.Token;

        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (!response.Headers.TryGetValues(SshApiProtocol.RequestIdHeader, out var echoedIds) ||
                !echoedIds.SequenceEqual([requestId], StringComparer.Ordinal))
            {
                throw new DaemonClientException("invalid_response", "The daemon response did not acknowledge the request identifier.");
            }

            if (response.Content.Headers.ContentLength > SshApiProtocol.MaxResponseBytes)
            {
                throw new DaemonClientException("invalid_response", "The daemon response exceeds the API size limit.");
            }

            await response.Content.LoadIntoBufferAsync(SshApiProtocol.MaxResponseBytes, token).ConfigureAwait(false);
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if (operationId is not null && (int)response.StatusCode >= 500)
                {
                    throw UnknownOutcome(operationId);
                }

                var error = await JsonSerializer.DeserializeAsync(stream, GetTypeInfo<ErrorResponse>(), token).ConfigureAwait(false);
                if (error is null || string.IsNullOrWhiteSpace(error.Code))
                {
                    throw new DaemonClientException("invalid_response", "The daemon returned an invalid error response.");
                }

                throw new DaemonClientException(error.Code, error.Message);
            }

            return await JsonSerializer.DeserializeAsync(stream, GetTypeInfo<T>(), token).ConfigureAwait(false)
                   ?? throw new DaemonClientException("invalid_response", "The daemon returned an empty response.");
        }
        catch (Exception exception) when (operationId is not null && dispatch.MayHaveSent &&
            (exception is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException or JsonException or
             DaemonClientException { Code: "invalid_response" }))
        {
            throw UnknownOutcome(operationId, exception);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DaemonClientException("request_timeout", "The daemon API request timed out.", exception);
        }
        catch (JsonException exception)
        {
            throw new DaemonClientException("invalid_response", "The daemon returned invalid JSON.", exception);
        }
    }

    /// <summary>Validates the identifier of a new durable remote operation.</summary>
    /// <param name="operationId">The caller's proposed operation identifier.</param>
    /// <exception cref="ArgumentException">The identifier is not a nonempty canonical lowercase GUID.</exception>
    private static void ValidateOperationId(string operationId)
    {
        if (!Guid.TryParseExact(operationId, "N", out var parsed) ||
            parsed == Guid.Empty ||
            !string.Equals(parsed.ToString("N"), operationId, StringComparison.Ordinal))
        {
            throw new ArgumentException("The operation identifier must be a lowercase GUID in N format.", nameof(operationId));
        }
    }

    /// <summary>Requires the authenticated write result to identify the requested operation.</summary>
    /// <param name="operation">The reported operation, if provided.</param>
    /// <param name="operationId">The operation being submitted or resolved.</param>
    /// <exception cref="DaemonClientException">The response cannot establish the result of the requested operation.</exception>
    private static void VerifyWriteResponse(OperationSnapshot? operation, string operationId)
    {
        if (!string.Equals(operation?.Id, operationId, StringComparison.Ordinal))
        {
            throw UnknownOutcome(operationId);
        }
    }

    /// <summary>Creates a consumable error without implying the server rejected an in-flight operation.</summary>
    /// <param name="operationId">The identifier to query on the same daemon.</param>
    /// <param name="innerException">The transport or response failure, when present.</param>
    /// <returns>A client exception conveying an unknown operation outcome.</returns>
    private static DaemonClientException UnknownOutcome(string operationId, Exception? innerException = null)
    {
        var message = $"The daemon did not confirm the operation outcome. Query operation {operationId} on the same node.";
        return innerException is null
            ? new DaemonClientException("operation_outcome_unknown", message) { OperationId = operationId }
            : new DaemonClientException("operation_outcome_unknown", message, innerException) { OperationId = operationId };
    }

    /// <summary>Copies a planning manifest without transmitting private tunnel key values.</summary>
    /// <param name="manifest">The full desired state, including any values intended for Apply.</param>
    /// <returns>A manifest that keeps public descriptors and omits secret values.</returns>
    /// <exception cref="ArgumentNullException">The manifest is null.</exception>
    private static ApplyManifest WithoutSecretValues(ApplyManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        return new ApplyManifest
        {
            SchemaVersion = manifest.SchemaVersion,
            NodeName = manifest.NodeName,
            BaseGeneration = manifest.BaseGeneration,
            RequestId = manifest.RequestId,
            Bird = manifest.Bird,
            Resources = manifest.Resources,
            Blobs = manifest.Blobs,
            Options = manifest.Options
        };
    }

    /// <summary>
    /// Serializes a value to UTF-8 JSON and wraps it in an HTTP content object.
    /// </summary>
    /// <typeparam name="T">The type of the value to serialize.</typeparam>
    /// <param name="value">The value to serialize.</param>
    /// <param name="typeInfo">The source-generated metadata for <typeparamref name="T"/>.</param>
    /// <returns>HTTP content carrying the JSON body with the correct content type.</returns>
    private static ByteArrayContent CreateJsonContent<T>(T value, JsonTypeInfo<T> typeInfo)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        return content;
    }

    /// <summary>
    /// Retrieves source-generated JSON metadata for a type from the shared serializer context.
    /// </summary>
    /// <typeparam name="T">The type whose metadata is required.</typeparam>
    /// <returns>The JSON type information registered for <typeparamref name="T"/>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when no metadata is registered for the type.</exception>
    private static JsonTypeInfo<T> GetTypeInfo<T>()
    {
        return Dn42JsonContext.Default.GetTypeInfo(typeof(T)) as JsonTypeInfo<T>
               ?? throw new InvalidOperationException($"No JSON type info is registered for {typeof(T).FullName}.");
    }

    /// <summary>Owns the transport and authenticated metadata of a connected daemon.</summary>
    /// <param name="Ssh">The authenticated SSH connection.</param>
    /// <param name="Http">The HTTP client bound to that device.</param>
    /// <param name="Info">The verified daemon information.</param>
    /// <param name="HostFingerprint">The locally provisioned and verified SSH fingerprint.</param>
    private sealed record ActiveConnection(
        ISshApiConnection Ssh,
        HttpClient Http,
        DaemonInfoResponse Info,
        string HostFingerprint);

    /// <summary>Tracks whether an HTTP request may have been transmitted over its single allowed channel.</summary>
    private sealed class DispatchState
    {
        /// <summary>Indicates that an exec channel has already been attempted.</summary>
        private int _opened;

        /// <summary>Indicates that HTTP bytes can have reached the verified peer.</summary>
        private int _writable;

        /// <summary>Gets whether the HTTP handler received a writable channel.</summary>
        public bool MayHaveSent
        {
            get
            {
                return Volatile.Read(ref _writable) != 0;
            }
        }

        /// <summary>Claims the only channel allowed for this HTTP request.</summary>
        /// <returns>Whether the request had not previously opened a channel.</returns>
        public bool TryOpenChannel()
        {
            return Interlocked.Exchange(ref _opened, 1) == 0;
        }

        /// <summary>Records that the handler can start sending bytes.</summary>
        public void MarkWritable()
        {
            Volatile.Write(ref _writable, 1);
        }
    }
}
