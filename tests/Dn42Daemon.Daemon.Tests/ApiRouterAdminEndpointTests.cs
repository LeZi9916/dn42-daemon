using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Process;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Admin;
using Dn42Daemon.Daemon.Api;
using Dn42Daemon.Daemon.Apply;
using Dn42Daemon.Daemon.Hosting;
using Dn42Daemon.Security.Sessions;
using Dn42Daemon.Security.Trust;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    /// <summary>
    /// Focused routing tests for the endpoint-ordering rules that are easy to regress:
    /// <c>/v1/session/logout</c> must seal before revoking, and a trust mutation must re-base the
    /// acting session before sealing (the trust version bump would otherwise fail the seal).
    /// </summary>
    public sealed class ApiRouterAdminEndpointTests
    {
        private static readonly byte[] s_sessionId = Enumerable.Range(0, ProtocolConstants.SessionIdBytes)
            .Select(static index => (byte)(index + 1))
            .ToArray();

        [Fact]
        public async Task LogoutSealsTheAckBeforeRevokingTheSession()
        {
            var root = CreateTempDirectory();
            try
            {
                var harness = await Harness.CreateAsync(root, TrustRole.Admin);
                var context = harness.CreateRequest("/v1/session/logout");

                await harness.Router.HandleAsync(context);

                Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
                Assert.Equal(["open", "seal", "revoke"], harness.Sessions.Calls);
                Assert.True(harness.Sessions.Revoked);
                Assert.NotEqual(0, context.Response.Headers[ProtocolConstants.CounterHeader].Count);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task TrustAddRefreshesTheActingSessionBeforeSealing()
        {
            var root = CreateTempDirectory();
            try
            {
                var harness = await Harness.CreateAsync(root, TrustRole.Admin);
                var context = harness.CreateRequest(
                    "/v1/trust/add",
                    new TrustAddRequest
                    {
                        Method = "pgp",
                        Name = "dev",
                        Role = "admin",
                        PublicKeyArmored = "-----BEGIN PGP PUBLIC KEY BLOCK-----"
                    });

                await harness.Router.HandleAsync(context);

                Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
                Assert.Equal(["open", "refresh-trust", "seal"], harness.Sessions.Calls);
                Assert.Contains(harness.Trust.Entries, static entry => string.Equals(entry.Name, "dev", StringComparison.Ordinal));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task TrustAddIsRejectedForReadOnlySessions()
        {
            var root = CreateTempDirectory();
            try
            {
                var harness = await Harness.CreateAsync(root, TrustRole.ReadOnly);
                var context = harness.CreateRequest(
                    "/v1/trust/add",
                    new TrustAddRequest
                    {
                        Method = "pgp",
                        Name = "dev",
                        Role = "admin",
                        PublicKeyArmored = "-----BEGIN PGP PUBLIC KEY BLOCK-----"
                    });

                await harness.Router.HandleAsync(context);

                Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
                Assert.DoesNotContain("refresh-trust", harness.Sessions.Calls);
                Assert.Empty(harness.Trust.Entries);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task GenerationsListIsAvailableToReadOnlySessions()
        {
            var root = CreateTempDirectory();
            try
            {
                var harness = await Harness.CreateAsync(root, TrustRole.ReadOnly);
                var context = harness.CreateRequest("/v1/generations/list", new GenerationsRequest { Limit = 5 });

                await harness.Router.HandleAsync(context);

                Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
                Assert.Contains("seal", harness.Sessions.Calls);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task MissingSessionHeaderIsRejectedBeforeBodyParsing()
        {
            var root = CreateTempDirectory();
            try
            {
                var harness = await Harness.CreateAsync(root, TrustRole.Admin);
                var context = harness.CreateRequest("/v1/state");
                // Drop the session header and send a malformed body: authentication must win.
                context.Request.Headers.Remove(ProtocolConstants.SessionHeader);
                var body = "{}"u8.ToArray();
                context.Request.Body = new MemoryStream(body);
                context.Request.ContentLength = body.Length;

                await harness.Router.HandleAsync(context);

                Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
                Assert.DoesNotContain("open", harness.Sessions.Calls);
                context.Response.Body.Position = 0;
                var payload = await new StreamReader(context.Response.Body).ReadToEndAsync();
                Assert.Contains("session_required", payload, StringComparison.Ordinal);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private sealed class Harness
        {
            private Harness(
                ApiRouter router,
                FakeSessionService sessions,
                TrustStore trust)
            {
                Router = router;
                Sessions = sessions;
                Trust = trust;
            }

            public ApiRouter Router { get; }

            public FakeSessionService Sessions { get; }

            public TrustStore Trust { get; }

            public static async Task<Harness> CreateAsync(string root, TrustRole role)
            {
                var configuration = new DaemonConfiguration
                {
                    NodeName = "cn1",
                    Storage = new StorageOptions
                    {
                        Root = root,
                        RuntimeDirectory = Path.Combine(root, "run")
                    },
                    Bird = new BirdOptions
                    {
                        Enabled = false,
                        Root = Path.Combine(root, "bird")
                    },
                    Network = new NetworkOptions { Backend = "runtime-only" }
                };

                Directory.CreateDirectory(configuration.Storage.Root);
                var store = new StateStore(root);
                var processRunner = new NoopProcessRunner();
                var coordinator = new ApplyCoordinator(
                    configuration,
                    store,
                    processRunner,
                    new OperationManager(),
                    NullLogger<ApplyCoordinator>.Instance);
                await coordinator.InitializeAsync(TestContext.Current.CancellationToken);

                var trust = new TrustStore(Path.Combine(root, "trusted"));
                await trust.LoadAsync(TestContext.Current.CancellationToken);
                var trustAdmin = new TrustAdminService(
                    trust,
                    static (_, _) => Task.FromResult("0123456789ABCDEF0123456789ABCDEF01234567"));
                var diagnostics = new DiagnosticsService(configuration, store, trust);

                var sessions = new FakeSessionService(role);
                var router = new ApiRouter(
                    configuration,
                    new DaemonIdentity
                    {
                        NodeName = "cn1",
                        DaemonVersion = "0.2.0-test",
                        PgpFingerprint = string.Empty,
                        PgpPublicKeyArmored = string.Empty
                    },
                    new IpAccessControl(["127.0.0.1/32"]),
                    sessions,
                    store,
                    coordinator,
                    new BirdStatusReader(processRunner, "/usr/sbin/birdc", null, TimeSpan.FromSeconds(1)),
                    new HistoryStore(root),
                    new AuditLog(root),
                    NullLogger<ApiRouter>.Instance,
                    diagnostics,
                    trustAdmin);

                return new Harness(router, sessions, trust);
            }

            public DefaultHttpContext CreateRequest(string path, object? body = null)
            {
                var context = new DefaultHttpContext();
                context.Connection.RemoteIpAddress = IPAddress.Loopback;
                context.Request.Method = HttpMethods.Post;
                context.Request.Path = path;
                context.Request.Headers[ProtocolConstants.ClientHeader] = ProtocolConstants.ClientHeaderValue;
                context.Request.Headers[ProtocolConstants.SessionHeader] = Dn42Daemon.Contracts.Encoding.Base64Url.Encode(s_sessionId);
                context.Response.Body = new MemoryStream();

                var payload = body is null
                    ? new EmptyRequest()
                    : body;
                var innerBytes = JsonSerializer.SerializeToUtf8Bytes(
                    payload,
                    Dn42JsonContext.Default.GetTypeInfo(payload.GetType())!);
                var envelope = new EncryptedEnvelope
                {
                    Sid = Dn42Daemon.Contracts.Encoding.Base64Url.Encode(s_sessionId),
                    Counter = 0,
                    RequestId = "req-1",
                    Ciphertext = innerBytes,
                    Tag = new byte[ProtocolConstants.TagBytes]
                };
                var envelopeBytes = JsonSerializer.SerializeToUtf8Bytes(
                    envelope,
                    Dn42JsonContext.Default.EncryptedEnvelope);
                context.Request.Body = new MemoryStream(envelopeBytes);
                context.Request.ContentLength = envelopeBytes.Length;
                return context;
            }
        }

        private sealed class FakeSessionService : ISessionService
        {
            private readonly TrustRole _role;

            public FakeSessionService(TrustRole role)
            {
                _role = role;
            }

            public List<string> Calls { get; } = [];

            public bool Revoked { get; private set; }

            public int ActiveSessionCount => 1;

            public Task<SessionCreationResult> CreateSessionAsync(
                SessionRequest request,
                CancellationToken cancellationToken)
            {
                return Task.FromResult(SessionCreationResult.Failed(SessionFailureReason.InvalidRequest));
            }

            public SessionLookupResult Lookup(ReadOnlySpan<byte> sessionId)
            {
                return SessionLookupResult.Found(_role, "pgp:TEST", DateTimeOffset.UtcNow.AddHours(1));
            }

            public SessionOpenResult OpenRequest(
                ReadOnlySpan<byte> sessionId,
                EncryptedEnvelope envelope,
                string method,
                string path)
            {
                Calls.Add("open");
                return SessionOpenResult.Opened(
                    envelope.Ciphertext,
                    envelope.Counter,
                    _role,
                    "pgp:TEST");
            }

            public SessionSealResult SealResponse(
                ReadOnlySpan<byte> sessionId,
                ReadOnlyMemory<byte> plaintext,
                string requestId,
                string method,
                string path)
            {
                Calls.Add("seal");
                return SessionSealResult.Sealed(new EncryptedEnvelope
                {
                    Sid = Dn42Daemon.Contracts.Encoding.Base64Url.Encode(s_sessionId),
                    Counter = 0,
                    RequestId = requestId,
                    Ciphertext = plaintext.ToArray(),
                    Tag = new byte[ProtocolConstants.TagBytes]
                });
            }

            public bool Revoke(ReadOnlySpan<byte> sessionId)
            {
                Calls.Add("revoke");
                Revoked = true;
                return true;
            }

            public bool RefreshTrustVersion(ReadOnlySpan<byte> sessionId)
            {
                Calls.Add("refresh-trust");
                return true;
            }

            public void RevokeAll()
            {
            }
        }

        private sealed class NoopProcessRunner : IProcessRunner
        {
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
}
