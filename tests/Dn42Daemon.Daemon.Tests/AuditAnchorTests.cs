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
    public sealed class AuditAnchorTests
    {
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

        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-anchor-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private sealed class FakeGpg : IGpgService
        {
            public byte[] LastSignedData { get; private set; } = [];

            public Task<GpgKeyResult> GetFingerprintAsync(string? keySpec, CancellationToken cancellationToken)
            {
                return Task.FromResult(GpgKeyResult.Found("0123456789ABCDEF0123456789ABCDEF01234567"));
            }

            public Task<GpgDataResult> ExportPublicKeyAsync(string fingerprint, CancellationToken cancellationToken)
            {
                return Task.FromResult(GpgDataResult.Ok("key"u8.ToArray()));
            }

            public Task<GpgDataResult> DecryptAsync(byte[] ciphertext, CancellationToken cancellationToken)
            {
                return Task.FromResult(GpgDataResult.Failed(GpgFailureReason.DecryptionFailed));
            }

            public Task<GpgDataResult> SignDetachedAsync(
                byte[] data,
                string fingerprint,
                CancellationToken cancellationToken)
            {
                LastSignedData = data;
                return Task.FromResult(GpgDataResult.Ok([1, 2, 3, 4]));
            }

            public Task<GpgVerifyResult> VerifyDetachedAsync(
                byte[] data,
                byte[] signature,
                string? expectedFingerprint,
                CancellationToken cancellationToken)
            {
                return Task.FromResult(GpgVerifyResult.Valid(expectedFingerprint ?? string.Empty));
            }
        }

        private sealed class CaptureHandler : HttpMessageHandler
        {
            private readonly HttpStatusCode _status;

            public CaptureHandler(HttpStatusCode status)
            {
                _status = status;
            }

            public List<CapturedRequest> Requests { get; } = [];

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

        private sealed record CapturedRequest(Uri RequestUri, byte[] Body);
    }
}
