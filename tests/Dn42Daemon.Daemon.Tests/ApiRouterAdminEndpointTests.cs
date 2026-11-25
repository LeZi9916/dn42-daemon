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
        /// <summary>
        /// Stores the s_sessionId value used by tests.
        /// </summary>
        private static readonly byte[] s_sessionId = Enumerable.Range(0, ProtocolConstants.SessionIdBytes)
            .Select(static index => (byte)(index + 1))
            .ToArray();

        /// <summary>
        /// Logout seals the ack before revoking the session.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

        /// <summary>
        /// Trust add refreshes the acting session before sealing.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

        /// <summary>
        /// Trust add is rejected for read only sessions.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

        /// <summary>
        /// Generations list is available to read only sessions.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

        /// <summary>
        /// Missing session header is rejected before body parsing.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

        /// <summary>
        /// Creates temp directory.
        /// </summary>
        /// <returns>The resulting string.</returns>
        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        /// <summary>
        /// Provides the harness implementation used by tests.
        /// </summary>
        private sealed class Harness
        {
            /// <summary>
            /// Initializes a new instance of the Harness class.
            /// </summary>
            /// <param name="router">The router.</param>
            /// <param name="sessions">The sessions.</param>
            /// <param name="trust">The trust.</param>
            private Harness(
                ApiRouter router,
                FakeSessionService sessions,
                TrustStore trust)
            {
                Router = router;
                Sessions = sessions;
                Trust = trust;
            }

            /// <summary>
            /// Gets the router.
            /// </summary>
            public ApiRouter Router { get; }

            /// <summary>
            /// Gets the sessions.
            /// </summary>
            public FakeSessionService Sessions { get; }

            /// <summary>
            /// Gets the trust.
            /// </summary>
            public TrustStore Trust { get; }

            /// <summary>
            /// Creates async.
            /// </summary>
            /// <param name="root">The root.</param>
            /// <param name="role">The role.</param>
            /// <returns>A task that represents the asynchronous operation.</returns>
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

            /// <summary>
            /// Creates request.
            /// </summary>
            /// <param name="path">The path.</param>
            /// <param name="body">The body.</param>
            /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Provides the fake session service implementation used by tests.
        /// </summary>
        private sealed class FakeSessionService : ISessionService
        {
            /// <summary>
            /// Stores the _role value used by tests.
            /// </summary>
            private readonly TrustRole _role;

            /// <summary>
            /// Initializes a new instance of the FakeSessionService class.
            /// </summary>
            /// <param name="role">The role.</param>
            public FakeSessionService(TrustRole role)
            {
                _role = role;
            }

            /// <summary>
            /// Gets the calls.
            /// </summary>
            public List<string> Calls { get; } = [];

            /// <summary>
            /// Gets or sets the revoked.
            /// </summary>
            public bool Revoked { get; private set; }

            /// <summary>
            /// Gets the active session count.
            /// </summary>
            public int ActiveSessionCount => 1;

            /// <summary>
            /// Creates session async.
            /// </summary>
            /// <param name="request">The request.</param>
            /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
            /// <returns>A task that represents the asynchronous operation.</returns>
            public Task<SessionCreationResult> CreateSessionAsync(
                SessionRequest request,
                CancellationToken cancellationToken)
            {
                return Task.FromResult(SessionCreationResult.Failed(SessionFailureReason.InvalidRequest));
            }

            /// <summary>
            /// Performs lookup.
            /// </summary>
            /// <param name="sessionId">The session id.</param>
            /// <returns>The computed result.</returns>
            public SessionLookupResult Lookup(ReadOnlySpan<byte> sessionId)
            {
                return SessionLookupResult.Found(_role, "pgp:TEST", DateTimeOffset.UtcNow.AddHours(1));
            }

            /// <summary>
            /// Performs open request.
            /// </summary>
            /// <param name="sessionId">The session id.</param>
            /// <param name="envelope">The envelope.</param>
            /// <param name="method">The method.</param>
            /// <param name="path">The path.</param>
            /// <returns>The computed result.</returns>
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

            /// <summary>
            /// Performs seal response.
            /// </summary>
            /// <param name="sessionId">The session id.</param>
            /// <param name="plaintext">The plaintext.</param>
            /// <param name="requestId">The request id.</param>
            /// <param name="method">The method.</param>
            /// <param name="path">The path.</param>
            /// <returns>The computed result.</returns>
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

            /// <summary>
            /// Performs revoke.
            /// </summary>
            /// <param name="sessionId">The session id.</param>
            /// <returns>True if the condition is satisfied; otherwise, false.</returns>
            public bool Revoke(ReadOnlySpan<byte> sessionId)
            {
                Calls.Add("revoke");
                Revoked = true;
                return true;
            }

            /// <summary>
            /// Performs refresh trust version.
            /// </summary>
            /// <param name="sessionId">The session id.</param>
            /// <returns>True if the condition is satisfied; otherwise, false.</returns>
            public bool RefreshTrustVersion(ReadOnlySpan<byte> sessionId)
            {
                Calls.Add("refresh-trust");
                return true;
            }

            /// <summary>
            /// Performs revoke all.
            /// </summary>
            public void RevokeAll()
            {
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
}
