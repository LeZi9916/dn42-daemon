using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Api;
using Dn42Daemon.Daemon.Apply;
using Dn42Daemon.Daemon.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>Tests authorization and request handling for the SSH-only management API.</summary>
public sealed class ApiRouterAdminEndpointTests
{
    /// <summary>Checks that only verified Unix peer credentials can grant API access.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(1002)]
    public async Task MissingOrUnknownPeerIsDenied(int? uid)
    {
        await using var harness = new Harness();
        var request = Harness.CreateRequest("/v2/info", uid: uid, method: HttpMethods.Get);
        request.Request.Headers["X-Dn42-Session"] = "legacy-session";
        request.Request.Headers["X-Dn42-User"] = "admin";

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status403Forbidden, request.Response.StatusCode);
    }

    /// <summary>Checks the node metadata is built from the current role and trusted Unix peer.</summary>
    [Fact]
    public async Task NodeInfoReturnsTheVerifiedActorAndRequestId()
    {
        await using var harness = new Harness();
        var request = Harness.CreateRequest("/v2/info", method: HttpMethods.Get);
        var requestId = Guid.NewGuid().ToString("N");
        request.Request.Headers[SshApiProtocol.RequestIdHeader] = requestId;

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);
        Assert.Equal(requestId, request.Response.Headers[SshApiProtocol.RequestIdHeader].ToString());
        request.Response.Body.Position = 0;
        var info = await JsonSerializer.DeserializeAsync(request.Response.Body,
            Dn42JsonContext.Default.DaemonInfoResponse, TestContext.Current.CancellationToken);
        Assert.NotNull(info);
        Assert.Equal("ssh:testuser", info.Actor);
        Assert.Equal("cn1", info.NodeName);
        Assert.Equal(TrustRole.ReadOnly, info.Role);
        Assert.Equal(2, info.ProtocolVersion);
    }

    /// <summary>Checks that the older public and encrypted endpoints are unavailable.</summary>
    [Theory]
    [InlineData("/v1/health", "GET")]
    [InlineData("/v1/session", "POST")]
    [InlineData("/v1/trust/add", "POST")]
    public async Task LegacyEndpointsDoNotDispatch(string path, string method)
    {
        await using var harness = new Harness("Admin");
        var request = Harness.CreateRequest(path, method: method);

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status404NotFound, request.Response.StatusCode);
    }

    /// <summary>Checks that read-only operators cannot reach privileged routes, even with identity headers.</summary>
    [Theory]
    [InlineData("/v2/validate")]
    [InlineData("/v2/apply")]
    [InlineData("/v2/apply/confirm")]
    [InlineData("/v2/apply/rollback")]
    [InlineData("/v2/reconcile")]
    [InlineData("/v2/generations/rollback")]
    [InlineData("/v2/diagnostics")]
    [InlineData("/v2/daemon/config")]
    [InlineData("/v2/audit")]
    public async Task ReadOnlyAccountsCannotRunPrivilegedEndpoints(string path)
    {
        await using var harness = new Harness();
        var request = Harness.CreateRequest(path);
        request.Request.Headers["X-Dn42-Role"] = "Admin";

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status403Forbidden, request.Response.StatusCode);
    }

    /// <summary>Checks an already connected account loses access when the policy is replaced.</summary>
    [Fact]
    public async Task RemovingTheAccountRevokesSubsequentRequests()
    {
        await using var harness = new Harness("Admin");
        var first = Harness.CreateRequest("/v2/info", method: HttpMethods.Get);
        await harness.Router.HandleAsync(first);
        Assert.Equal(StatusCodes.Status200OK, first.Response.StatusCode);

        harness.Access.Replace(new SshAccessOptions());
        var revoked = Harness.CreateRequest("/v2/info", method: HttpMethods.Get);
        await harness.Router.HandleAsync(revoked);
        Assert.Equal(StatusCodes.Status403Forbidden, revoked.Response.StatusCode);
    }

    /// <summary>Checks that an orphaned blob is inaccessible even if its digest is known.</summary>
    [Fact]
    public async Task FilesOnlyReturnsReferencedContent()
    {
        await using var harness = new Harness();
        var referenced = harness.State.PutBlob([1, 2, 3]);
        var orphaned = harness.State.PutBlob([4, 5, 6]);
        harness.State.SaveState(new StateSnapshot
        {
            NodeName = "cn1",
            CurrentGeneration = 1,
            CurrentGenerationId = "generation",
            Assets = [new BirdAssetDescriptor { Id = "example", Path = "assets/example", Sha256 = referenced }]
        });
        var request = Harness.CreateRequest("/v2/files",
            new FilesRequest { Hashes = [referenced, orphaned, referenced] });

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);
        request.Response.Body.Position = 0;
        var files = await JsonSerializer.DeserializeAsync(request.Response.Body,
            Dn42JsonContext.Default.FilesResponse, TestContext.Current.CancellationToken);
        Assert.NotNull(files);
        Assert.Equal([1, 2, 3], files.Blobs[referenced]);
        Assert.DoesNotContain(orphaned, files.Blobs.Keys);
    }

    /// <summary>Checks that history pages read newest first and do not return the preceding page.</summary>
    [Fact]
    public async Task HistoryReturnsTheRequestedPageAndNextOffset()
    {
        await using var harness = new Harness();
        for (var index = 0; index < 4; index++)
        {
            harness.History.Append(new HistoryEntry
            {
                OperationId = $"operation-{index}",
                Actor = "ssh:testuser",
                Action = "apply",
                Result = "succeeded",
                Timestamp = DateTimeOffset.UnixEpoch.AddSeconds(index),
                Summary = "租户修改"
            });
        }

        var request = Harness.CreateRequest("/v2/history", new HistoryRequest { Limit = 1, Offset = 1 });
        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);
        request.Response.Body.Position = 0;
        var history = await JsonSerializer.DeserializeAsync(request.Response.Body,
            Dn42JsonContext.Default.HistoryResponse, TestContext.Current.CancellationToken);
        Assert.NotNull(history);
        var entry = Assert.Single(history.Entries);
        Assert.Equal("operation-2", entry.OperationId);
        Assert.Equal("租户修改", entry.Summary);
        Assert.Equal(2, history.NextOffset);
    }

    /// <summary>Checks that a preflight request which includes a secret value is rejected.</summary>
    [Theory]
    [InlineData("/v2/plan")]
    [InlineData("/v2/validate")]
    public async Task PreflightRejectsSecretValues(string path)
    {
        await using var harness = new Harness("Admin");
        var request = Harness.CreateRequest(path, new PlanRequest
        {
            Manifest = new ApplyManifest
            {
                NodeName = "cn1",
                RequestId = "preview",
                SecretValues = new Dictionary<string, string> { ["key"] = "value" }
            }
        });

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, request.Response.StatusCode);
    }

    /// <summary>Checks that durable apply attempts survive restart and prevent replay with a different body.</summary>
    [Fact]
    public async Task ApplyIdempotencySurvivesCoordinatorRestart()
    {
        await using var harness = new Harness("Admin");
        var operationId = Guid.NewGuid().ToString("N");
        var payload = new ApplyRequest
        {
            OperationId = operationId,
            Manifest = CreateChangedManifest("apply")
        };
        var first = Harness.CreateRequest("/v2/apply", payload);
        await harness.Router.HandleAsync(first);
        Assert.Equal(StatusCodes.Status200OK, first.Response.StatusCode);
        var originalGeneration = harness.State.LoadState()!.CurrentGeneration;

        await using var restarted = new Harness("Admin", harness.Root);
        var duplicate = Harness.CreateRequest("/v2/apply", payload);
        await restarted.Router.HandleAsync(duplicate);
        Assert.Equal(StatusCodes.Status200OK, duplicate.Response.StatusCode);
        Assert.Equal(originalGeneration, restarted.State.LoadState()!.CurrentGeneration);
        Assert.Equal(OperationState.Succeeded,
            restarted.Coordinator.GetOperation(operationId, "ssh:testuser", isAdmin: false)?.State);
        Assert.Null(restarted.Coordinator.GetOperation(operationId, "ssh:other", isAdmin: false));

        var conflicting = Harness.CreateRequest("/v2/apply", new ApplyRequest
        {
            OperationId = operationId,
            Manifest = CreateChangedManifest("different")
        });
        await restarted.Router.HandleAsync(conflicting);
        Assert.Equal(StatusCodes.Status409Conflict, conflicting.Response.StatusCode);
    }

    /// <summary>Tests the durable apply boundary independently of the HTTP response stream.</summary>
    [Fact]
    public async Task AcceptedApplyContinuesAfterDisconnect()
    {
        await using var harness = new Harness("Admin");
        using var disconnected = new CancellationTokenSource();
        var operationId = Guid.NewGuid().ToString("N");

        var outcome = await harness.Coordinator.ApplyFromApiAsync(
            CreateChangedManifest("apply-while-disconnected"),
            "ssh:testuser", operationId, () =>
            {
                disconnected.Cancel();
                return true;
            }, disconnected.Token);

        Assert.Equal(OperationState.Succeeded, outcome.State);
        Assert.Equal(operationId, harness.State.LoadState()?.LastApply?.OperationId);
    }

    /// <summary>Checks an obsolete rollback cannot clear or overwrite a different pending operation.</summary>
    [Fact]
    public async Task StaleRollbackLeavesTheCurrentPendingOperationIntact()
    {
        await using var harness = new Harness("Admin");
        _ = harness.Coordinator.Operations.Create("old", OperationState.Succeeded);
        harness.State.SaveState(new StateSnapshot
        {
            NodeName = "cn1",
            CurrentGenerationId = "generation",
            Pending = new PendingConfirmation
            {
                OperationId = "current",
                Deadline = DateTimeOffset.UtcNow.AddMinutes(1)
            }
        });

        await harness.Router.HandleAsync(Harness.CreateRequest(
            "/v2/apply/rollback", new RollbackRequest { OperationId = "old" }));

        Assert.Equal("current", harness.State.LoadState()?.Pending?.OperationId);
        Assert.Equal(OperationState.Succeeded, harness.Coordinator.Operations.Get("old")?.State);
    }

    /// <summary>Checks a valid descriptor can be previewed and that apply requires the corresponding value.</summary>
    [Fact]
    public async Task PreflightAcceptsAnUnuploadedWireGuardSecretDescriptor()
    {
        await using var harness = new Harness("Admin");
        var data = CreateChangedManifest("preview");
        var digest = ContentHash.Sha256Hex(Convert.ToBase64String(new byte[32]));
        var manifest = new ApplyManifest
        {
            NodeName = data.NodeName,
            RequestId = data.RequestId,
            Bird = data.Bird,
            Blobs = data.Blobs,
            Resources = new DesiredResources
            {
                Tunnels =
                [
                    new TunnelDesired
                    {
                        Id = "wg0",
                        Name = "wg0",
                        Kind = TunnelKind.WireGuard,
                        WireGuard = new WireGuardSettings { PrivateKeyRef = "wg0-key" }
                    }
                ],
                Secrets = [new SecretDescriptor { Id = "wg0-key", Label = "wg0-key", Sha256 = digest }]
            }
        };

        var preview = Harness.CreateRequest("/v2/validate", new ValidateRequest { Manifest = manifest });
        await harness.Router.HandleAsync(preview);
        Assert.Equal(StatusCodes.Status200OK, preview.Response.StatusCode);

        var apply = Harness.CreateRequest("/v2/apply",
            new ApplyRequest { OperationId = Guid.NewGuid().ToString("N"), Manifest = manifest });
        await harness.Router.HandleAsync(apply);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, apply.Response.StatusCode);
        Assert.False(harness.State.HasSecret("wg0-key"));
    }

    /// <summary>Checks that revocation before admission leaves no durable apply record.</summary>
    [Fact]
    public async Task RevokedQueuedApplyDoesNotBegin()
    {
        await using var harness = new Harness("Admin");
        var operationId = Guid.NewGuid().ToString("N");

        var error = await Assert.ThrowsAsync<ApplyException>(() => harness.Coordinator.ApplyFromApiAsync(
            CreateChangedManifest("revoked"), "ssh:testuser", operationId,
            static () => false, TestContext.Current.CancellationToken));

        Assert.Equal("forbidden", error.Code);
        Assert.Null(harness.Coordinator.GetOperation(operationId, "ssh:testuser", isAdmin: false));
        Assert.Null(harness.State.LoadState());
    }

    /// <summary>Checks that invalid confirmation deadlines fail before recording a generation or touching state.</summary>
    /// <param name="seconds">The invalid confirmation override.</param>
    [Theory]
    [InlineData(0)]
    [InlineData(3601)]
    public async Task InvalidCommitDeadlineFailsBeforeMutation(int seconds)
    {
        await using var harness = new Harness("Admin");
        var desired = CreateChangedManifest("invalid-timeout");
        var id = Guid.NewGuid().ToString("N");
        var request = Harness.CreateRequest("/v2/apply", new ApplyRequest
        {
            OperationId = id,
            Manifest = new ApplyManifest
            {
                NodeName = desired.NodeName,
                RequestId = desired.RequestId,
                Bird = desired.Bird,
                Blobs = desired.Blobs,
                Options = new ManifestOptions { CommitConfirmSeconds = seconds }
            }
        });

        await harness.Router.HandleAsync(request);

        Assert.Equal(StatusCodes.Status422UnprocessableEntity, request.Response.StatusCode);
        Assert.Null(harness.Coordinator.GetOperation(id, "ssh:testuser", isAdmin: true));
        Assert.Null(harness.State.LoadState());
        Assert.Empty(harness.State.ListGenerations());
    }

    /// <summary>Checks that a manual reconcile repeats its durable outcome after a daemon restart.</summary>
    [Fact]
    public async Task ReconcileIsIdempotentAcrossRestart()
    {
        await using var harness = new Harness("Admin");
        var id = Guid.NewGuid().ToString("N");
        var request = Harness.CreateRequest("/v2/reconcile", new ReconcileRequest { OperationId = id });
        await harness.Router.HandleAsync(request);
        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);

        await using var restart = new Harness("Admin", harness.Root);
        var again = Harness.CreateRequest("/v2/reconcile", new ReconcileRequest { OperationId = id });
        await restart.Router.HandleAsync(again);
        Assert.Equal(StatusCodes.Status200OK, again.Response.StatusCode);
        var outcome = restart.Coordinator.GetOperation(id, "ssh:testuser", isAdmin: false);
        Assert.Equal(OperationState.Succeeded, outcome?.State);
        Assert.False(outcome!.Result!.Changed);
    }

    /// <summary>Checks that a generation rollback uses the original operation ID and request digest.</summary>
    [Fact]
    public async Task GenerationRollbackUsesDurableOperationId()
    {
        await using var harness = new Harness("Admin");
        await harness.Coordinator.ApplyAsync(
            CreateChangedManifest("generation"), "ssh:testuser", TestContext.Current.CancellationToken);
        var id = Guid.NewGuid().ToString("N");
        var request = Harness.CreateRequest("/v2/generations/rollback",
            new RollbackRequest { OperationId = id, Generation = 1 });
        await harness.Router.HandleAsync(request);
        Assert.Equal(StatusCodes.Status200OK, request.Response.StatusCode);

        await using var restart = new Harness("Admin", harness.Root);
        var replay = Harness.CreateRequest("/v2/generations/rollback",
            new RollbackRequest { OperationId = id, Generation = 1 });
        await restart.Router.HandleAsync(replay);
        Assert.Equal(StatusCodes.Status200OK, replay.Response.StatusCode);
        Assert.Equal(OperationState.Succeeded, restart.Coordinator.GetOperation(id, "ssh:testuser", isAdmin: false)?.State);

        var conflict = Harness.CreateRequest("/v2/generations/rollback",
            new RollbackRequest { OperationId = id, Generation = 2 });
        await restart.Router.HandleAsync(conflict);
        Assert.Equal(StatusCodes.Status409Conflict, conflict.Response.StatusCode);
    }

    /// <summary>Builds a small apply that creates a generation.</summary>
    /// <param name="requestId">Identifier of the test request.</param>
    /// <returns>A manifest containing an enabled BIRD block.</returns>
    private static ApplyManifest CreateChangedManifest(string requestId)
    {
        var data = "define EXAMPLE_VALUE = 42;\n"u8.ToArray();
        var hash = ContentHash.Sha256Hex(data);
        return new ApplyManifest
        {
            NodeName = "cn1",
            RequestId = requestId,
            Bird = new BirdDesiredState
            {
                Blocks =
                [
                    new BirdBlockDescriptor
                    {
                        Id = "example",
                        Scope = BirdBlockScope.Node,
                        Kind = BirdBlockKind.Defines,
                        Sha256 = hash,
                        Size = data.Length
                    }
                ]
            },
            Blobs = new Dictionary<string, byte[]> { [hash] = data }
        };
    }

    /// <summary>Owns a router, policy and scratch state directory for endpoint tests.</summary>
    private sealed class Harness : IAsyncDisposable
    {
        /// <summary>Indicates whether this harness owns its storage directory.</summary>
        private readonly bool _ownsRoot;

        /// <summary>Creates a router with one trusted Unix peer.</summary>
        /// <param name="role">Role granted to the test account.</param>
        /// <param name="root">Optional existing state directory for restart tests.</param>
        public Harness(string role = "ReadOnly", string? root = null)
        {
            _ownsRoot = root is null;
            Root = root ?? Path.Combine(Path.GetTempPath(), $"dn42-api-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
            var configuration = new DaemonConfiguration
            {
                NodeName = "cn1",
                Storage = new StorageOptions { Root = Root, RuntimeDirectory = Path.Combine(Root, "run") },
                Bird = new BirdOptions { Enabled = false, Root = Path.Combine(Root, "bird") },
                Network = new NetworkOptions { Backend = "runtime-only" }
            };
            Access = new SshAccessPolicy(new SshAccessOptions
            {
                Principals = [new SshAccessPrincipal { Uid = 1001, Account = "testuser", Role = role }]
            });
            State = new StateStore(Root);
            History = new HistoryStore(Root);
            var runner = new NoopProcessRunner();
            Coordinator = new ApplyCoordinator(
                configuration, State, runner, new OperationManager(), NullLogger<ApplyCoordinator>.Instance);
            Router = new ApiRouter(
                configuration, new DaemonIdentity { NodeName = "cn1", DaemonVersion = "test" }, State,
                Coordinator, new BirdStatusReader(runner, "birdc", null, TimeSpan.FromSeconds(1)),
                History, new AuditLog(Root), NullLogger<ApiRouter>.Instance, Access);
        }

        /// <summary>Gets the isolated storage directory.</summary>
        public string Root { get; }

        /// <summary>Gets the router under test.</summary>
        public ApiRouter Router { get; }

        /// <summary>Gets the current peer authorization policy.</summary>
        public SshAccessPolicy Access { get; }

        /// <summary>Gets the state store used by the router.</summary>
        public StateStore State { get; }

        /// <summary>Gets the history store used by the router.</summary>
        public HistoryStore History { get; }

        /// <summary>Gets the apply coordinator used by the router.</summary>
        public ApplyCoordinator Coordinator { get; }

        /// <summary>Creates a request with source-generated JSON and an optional Unix peer feature.</summary>
        /// <param name="path">Path of the endpoint.</param>
        /// <param name="payload">Optional request body.</param>
        /// <param name="uid">Unix UID or null to omit peer credentials.</param>
        /// <param name="method">HTTP request method.</param>
        /// <returns>A request with memory-backed streams.</returns>
        public static DefaultHttpContext CreateRequest(
            string path, object? payload = null, int? uid = 1001, string method = "POST")
        {
            var context = new DefaultHttpContext();
            if (uid is { } userId)
            {
                context.Features.Set(new SshPeerUidFeature((uint)userId));
            }

            context.Request.Path = path;
            context.Request.Method = method;
            var value = payload ?? new EmptyRequest();
            var bytes = JsonSerializer.SerializeToUtf8Bytes(value, Dn42JsonContext.Default.GetTypeInfo(value.GetType())!);
            context.Request.Body = new MemoryStream(bytes);
            context.Request.ContentLength = bytes.Length;
            context.Response.Body = new MemoryStream();
            return context;
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            Router.Dispose();
            await Coordinator.DisposeAsync();
            if (_ownsRoot)
            {
                Directory.Delete(Root, recursive: true);
            }
        }
    }

    /// <summary>
    /// Provides the noop process runner implementation used by tests.
    /// </summary>
    private sealed class NoopProcessRunner : IProcessRunner
    {
        /// <summary>
        /// Performs run async.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="timeout">The timeout.</param>
        /// <param name="workingDirectory">The working directory.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            return Task.FromResult(new ProcessResult { ExitCode = 0 });
        }
    }
}
