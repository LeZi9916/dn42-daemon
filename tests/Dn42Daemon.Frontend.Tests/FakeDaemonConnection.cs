using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;

namespace Dn42Daemon.Frontend.Tests
{
    internal sealed class FakeDaemonConnection : IConnectionService
    {
        public bool IsConnected { get; private set; }

        public string NodeName { get; private set; } = string.Empty;

        public string Fingerprint { get; private set; } = string.Empty;

        public ConnectionProfileModel? ActiveProfile { get; private set; }

        public event EventHandler? ConnectionChanged;

        public Exception? Failure { get; set; }

        public StateSnapshot? State { get; set; }

        public PlanResult Plan { get; set; } = new();

        public ValidateResponse Validation { get; set; } = new() { Valid = true };

        public OperationSnapshot ApplyOperation { get; set; } = CreateOperation("apply", OperationState.Succeeded);

        public OperationSnapshot ConfirmOperation { get; set; } = CreateOperation("confirm", OperationState.Succeeded);

        public OperationSnapshot RollbackOperation { get; set; } = CreateOperation("rollback", OperationState.RolledBack);

        public BirdStatusSnapshot BirdStatus { get; set; } = new()
        {
            Version = "2.16.1",
            RouterId = "172.20.0.1",
            ServerTime = "2026-01-01 00:00:00",
            LastReconfiguration = "2026-01-01 00:00:00",
            Uptime = "01:00:00",
            Raw = "BIRD 2.16.1 ready."
        };

        public List<BirdProtocolRow> Protocols { get; } = [];

        public List<HistoryEntry> History { get; } = [];

        public List<ApplyManifest> ValidatedManifests { get; } = [];

        public List<ApplyManifest> PlannedManifests { get; } = [];

        public List<ApplyManifest> AppliedManifests { get; } = [];

        public int ConnectCount { get; private set; }

        public int TestCount { get; private set; }

        public int DisconnectCount { get; private set; }

        public int PullCount { get; private set; }

        public int ValidateCount { get; private set; }

        public int PlanCount { get; private set; }

        public int ApplyCount { get; private set; }

        public int ConfirmCount { get; private set; }

        public int RollbackCount { get; private set; }

        public string? LastOperationId { get; private set; }

        public void SimulateConnected(string nodeName, string fingerprint = "0123456789ABCDEF0123456789ABCDEF01234567")
        {
            IsConnected = true;
            NodeName = nodeName;
            Fingerprint = fingerprint;
            ActiveProfile = new ConnectionProfileModel
            {
                NodeName = nodeName,
                PinnedPgpFingerprint = fingerprint
            };
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
        }

        public Task<IdentityResponse> ConnectAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConnectCount++;
            ThrowIfFailing();
            ArgumentNullException.ThrowIfNull(profile);
            IsConnected = true;
            NodeName = profile.NodeName;
            Fingerprint = profile.PinnedPgpFingerprint;
            ActiveProfile = profile;
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
            return Task.FromResult(CreateIdentity(profile.NodeName, profile.PinnedPgpFingerprint));
        }

        public Task<IdentityResponse> TestAsync(
            ConnectionProfileModel profile,
            IClientIdentity identity,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TestCount++;
            ThrowIfFailing();
            ArgumentNullException.ThrowIfNull(profile);
            return Task.FromResult(CreateIdentity(profile.NodeName, profile.PinnedPgpFingerprint));
        }

        public Task DisconnectAsync()
        {
            DisconnectCount++;
            IsConnected = false;
            NodeName = string.Empty;
            Fingerprint = string.Empty;
            ActiveProfile = null;
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
            return Task.CompletedTask;
        }

        public Task<StateSnapshot> GetStateAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PullCount++;
            ThrowIfFailing();
            return Task.FromResult(State ?? throw new InvalidOperationException("Fake state is not configured."));
        }

        public Task<PlanResult> PlanAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PlanCount++;
            ThrowIfFailing();
            PlannedManifests.Add(manifest);
            return Task.FromResult(Plan);
        }

        public Task<ValidateResponse> ValidateAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ValidateCount++;
            ThrowIfFailing();
            ValidatedManifests.Add(manifest);
            return Task.FromResult(Validation);
        }

        public Task<OperationSnapshot> ApplyAsync(ApplyManifest manifest, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ApplyCount++;
            ThrowIfFailing();
            AppliedManifests.Add(manifest);
            return Task.FromResult(ApplyOperation);
        }

        public Task<OperationSnapshot> ConfirmAsync(string operationId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ConfirmCount++;
            ThrowIfFailing();
            LastOperationId = operationId;
            return Task.FromResult(ConfirmOperation);
        }

        public Task<OperationSnapshot> RollbackAsync(string operationId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RollbackCount++;
            ThrowIfFailing();
            LastOperationId = operationId;
            return Task.FromResult(RollbackOperation);
        }

        public Task<BirdStatusSnapshot> GetBirdStatusAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult(BirdStatus);
        }

        public Task<IReadOnlyList<BirdProtocolRow>> GetBirdProtocolsAsync(
            bool includeAll,
            string? protocolName,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult<IReadOnlyList<BirdProtocolRow>>([.. Protocols]);
        }

        public Task<IReadOnlyList<HistoryEntry>> GetHistoryAsync(int limit, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ThrowIfFailing();
            return Task.FromResult<IReadOnlyList<HistoryEntry>>([.. History.Take(limit)]);
        }

        public static StateSnapshot CreateState(string nodeName, long generation)
        {
            return new StateSnapshot
            {
                NodeName = nodeName,
                CurrentGeneration = generation,
                CurrentGenerationId = "gen-" + generation.ToString(System.Globalization.CultureInfo.InvariantCulture)
            };
        }

        public static OperationSnapshot CreateOperation(
            string id,
            OperationState state,
            ApplyResult? result = null,
            string? error = null)
        {
            return new OperationSnapshot
            {
                Id = id,
                State = state,
                Progress = 100,
                StartedAt = DateTimeOffset.UtcNow.AddSeconds(-2),
                CompletedAt = DateTimeOffset.UtcNow,
                Error = error,
                Result = result
            };
        }

        private static IdentityResponse CreateIdentity(string nodeName, string fingerprint)
        {
            return new IdentityResponse
            {
                NodeName = nodeName,
                DaemonVersion = "0.1.0-test",
                ApiVersion = "v1",
                PgpFingerprint = fingerprint,
                PgpPublicKeyArmored = "-----BEGIN PGP PUBLIC KEY BLOCK-----\n\nZmFrZQ==\n-----END PGP PUBLIC KEY BLOCK-----"
            };
        }

        private void ThrowIfFailing()
        {
            if (Failure is not null)
            {
                throw Failure;
            }
        }
    }
}
