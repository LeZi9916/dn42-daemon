using Dn42Daemon.Contracts.Json;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Audit;
using Dn42Daemon.Daemon.Hosting;
using Dn42Daemon.Security.Gpg;
using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    /// <summary>
    /// Contains unit tests for audit anchor.
    /// </summary>
    public sealed class AuditAnchorTests
    {
        /// <summary>
        /// Signs stores and publishes audit head.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task SignsStoresAndPublishesAuditHead()
        {
            var root = CreateTempDirectory();
            try
            {
                var audit = new AuditLog(root);
                audit.Append(Entry("r1"));
                audit.Append(Entry("r2"));
                var gpg = new FakeGpg();
                var handler = new CaptureHandler(HttpStatusCode.OK);
                var configuration = CreateConfiguration(root);
                var identity = new DaemonIdentity
                {
                    NodeName = "cn1",
                    DaemonVersion = "test",
                    PgpFingerprint = "0123456789ABCDEF0123456789ABCDEF01234567"
                };
                await using var service = new AuditAnchorService(
                    configuration,
                    identity,
                    audit,
                    gpg,
                    NullLogger<AuditAnchorService>.Instance,
                    new HttpClient(handler));

                var published = await service.RunOnceAsync(TestContext.Current.CancellationToken);

                Assert.True(published);
                Assert.Single(handler.Requests);
                Assert.Equal("https://anchor.example.test/v1", handler.Requests[0].RequestUri!.ToString());
                var document = JsonSerializer.Deserialize<AuditAnchorDocument>(
                    handler.Requests[0].Body,
                    Dn42JsonContext.Default.AuditAnchorDocument);
                Assert.NotNull(document);
                Assert.Equal(2, document.Payload.EntryCount);
                Assert.Equal("cn1", document.Payload.NodeName);
                Assert.NotEmpty(document.Signature);
                var canonical = AuditAnchorCanonicalizer.Build(document.Payload);
                Assert.Equal(canonical, gpg.LastSignedData);

                var anchors = Directory.GetFiles(Path.Combine(root, "audit", "anchors"), "anchor-*.json");
                Assert.Single(anchors);
                Assert.True(File.Exists(anchors[0] + ".sent"));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>
        /// Failed publish keeps pending anchor.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task FailedPublishKeepsPendingAnchor()
        {
            var root = CreateTempDirectory();
            try
            {
                var audit = new AuditLog(root);
                audit.Append(Entry("r1"));
                var configuration = CreateConfiguration(root);
                var identity = new DaemonIdentity
                {
                    NodeName = "cn1",
                    DaemonVersion = "test",
                    PgpFingerprint = "0123456789ABCDEF0123456789ABCDEF01234567"
                };
                await using var service = new AuditAnchorService(
                    configuration,
                    identity,
                    audit,
                    new FakeGpg(),
                    NullLogger<AuditAnchorService>.Instance,
                    new HttpClient(new CaptureHandler(HttpStatusCode.InternalServerError)));

                var published = await service.RunOnceAsync(TestContext.Current.CancellationToken);

                Assert.False(published);
                var anchors = Directory.GetFiles(Path.Combine(root, "audit", "anchors"), "anchor-*.json");
                Assert.Single(anchors);
                Assert.False(File.Exists(anchors[0] + ".sent"));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>
        /// Creates configuration.
        /// </summary>
        /// <param name="root">The root.</param>
        /// <returns>The computed result.</returns>
        private static DaemonConfiguration CreateConfiguration(string root)
        {
            return new DaemonConfiguration
            {
                NodeName = "cn1",
                Storage = new StorageOptions { Root = root },
                AuditAnchor = new AuditAnchorOptions
                {
                    Enabled = true,
                    Endpoint = "https://anchor.example.test/v1",
                    IntervalSeconds = 60,
                    TimeoutSeconds = 5
                }
            };
        }

        /// <summary>
        /// Performs entry.
        /// </summary>
        /// <param name="requestId">The request id.</param>
        /// <returns>The computed result.</returns>
        private static AuditEntry Entry(string requestId)
        {
            return new AuditEntry
            {
                Timestamp = DateTimeOffset.UtcNow,
                Actor = "tester",
                AuthMethod = "session",
                RequestId = requestId,
                NodeName = "cn1",
                Action = "test",
                Result = "succeeded"
            };
        }

        /// <summary>
        /// Creates temp directory.
        /// </summary>
        /// <returns>The resulting string.</returns>
        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-anchor-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        /// <summary>
        /// Provides the fake gpg implementation used by tests.
        /// </summary>
        private sealed class FakeGpg : IGpgService
        {
            /// <summary>
            /// Gets or sets the last signed data.
            /// </summary>
            public byte[] LastSignedData { get; private set; } = [];

            /// <summary>
            /// Gets fingerprint async.
            /// </summary>
            /// <param name="keySpec">The key spec.</param>
            /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
            /// <returns>A task that represents the asynchronous operation.</returns>
            public Task<GpgKeyResult> GetFingerprintAsync(string? keySpec, CancellationToken cancellationToken)
            {
                return Task.FromResult(GpgKeyResult.Found("0123456789ABCDEF0123456789ABCDEF01234567"));
            }

            /// <summary>
            /// Performs export public key async.
            /// </summary>
            /// <param name="fingerprint">The fingerprint.</param>
            /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
            /// <returns>A task that represents the asynchronous operation.</returns>
            public Task<GpgDataResult> ExportPublicKeyAsync(string fingerprint, CancellationToken cancellationToken)
            {
                return Task.FromResult(GpgDataResult.Ok("key"u8.ToArray()));
            }

            /// <summary>
            /// Performs decrypt async.
            /// </summary>
            /// <param name="ciphertext">The ciphertext.</param>
            /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
            /// <returns>A task that represents the asynchronous operation.</returns>
            public Task<GpgDataResult> DecryptAsync(byte[] ciphertext, CancellationToken cancellationToken)
            {
                return Task.FromResult(GpgDataResult.Failed(GpgFailureReason.DecryptionFailed));
            }

            /// <summary>
            /// Performs sign detached async.
            /// </summary>
            /// <param name="data">The data.</param>
            /// <param name="fingerprint">The fingerprint.</param>
            /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
            /// <returns>A task that represents the asynchronous operation.</returns>
            public Task<GpgDataResult> SignDetachedAsync(
                byte[] data,
                string fingerprint,
                CancellationToken cancellationToken)
            {
                LastSignedData = data;
                return Task.FromResult(GpgDataResult.Ok([1, 2, 3, 4]));
            }

            /// <summary>
            /// Performs verify detached async.
            /// </summary>
            /// <param name="data">The data.</param>
            /// <param name="signature">The signature.</param>
            /// <param name="expectedFingerprint">The expected fingerprint.</param>
            /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
            /// <returns>A task that represents the asynchronous operation.</returns>
            public Task<GpgVerifyResult> VerifyDetachedAsync(
                byte[] data,
                byte[] signature,
                string? expectedFingerprint,
                CancellationToken cancellationToken)
            {
                return Task.FromResult(GpgVerifyResult.Valid(expectedFingerprint ?? string.Empty));
            }
        }

        /// <summary>
        /// Provides the capture handler implementation used by tests.
        /// </summary>
        private sealed class CaptureHandler : HttpMessageHandler
        {
            /// <summary>
            /// Stores the _status value used by tests.
            /// </summary>
            private readonly HttpStatusCode _status;

            /// <summary>
            /// Initializes a new instance of the CaptureHandler class.
            /// </summary>
            /// <param name="status">The status.</param>
            public CaptureHandler(HttpStatusCode status)
            {
                _status = status;
            }

            /// <summary>
            /// Gets the requests.
            /// </summary>
            public List<CapturedRequest> Requests { get; } = [];

            /// <summary>
            /// Performs send async.
            /// </summary>
            /// <param name="request">The request.</param>
            /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
            /// <returns>A task that represents the asynchronous operation.</returns>
            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request,
                CancellationToken cancellationToken)
            {
                var body = request.Content is null
                    ? []
                    : await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
                Requests.Add(new CapturedRequest(request.RequestUri!, body));
                return new HttpResponseMessage(_status);
            }
        }

        /// <summary>
        /// Represents captured request used by tests.
        /// </summary>
        /// <param name="RequestUri">The request uri.</param>
        /// <param name="Body">The body.</param>
        private sealed record CapturedRequest(Uri RequestUri, byte[] Body);
    }
}
