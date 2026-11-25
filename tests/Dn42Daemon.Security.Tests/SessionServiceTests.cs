using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Protocol;
using Dn42Daemon.Security.Sessions;
using Dn42Daemon.Security.Tests.TestSupport;
using System.Text;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    public sealed class SessionServiceTests
    {
        [Fact]
        public async Task CreateSessionAcceptsValidOpenPgpHandshake()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;

            var result = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.True(result.Success, result.Failure.ToString());
            Assert.Equal(SessionFailureReason.None, result.Failure);
            Assert.Equal(TrustRole.Admin, result.Role);
            Assert.Equal(TestData.ClientIdentity, result.Identity);
            Assert.NotNull(result.Response);

            var response = result.Response!;
            Assert.Equal(ProtocolConstants.Version, response.V);
            Assert.Equal(client.SessionId, response.SessionId);
            Assert.Equal(ProtocolConstants.NonceBytes, response.ServerNonce.Length);
            Assert.Equal(TestData.NodeName, response.ServerIdentity);
            Assert.Empty(response.Signature);
            Assert.True(response.ExpiresAt > response.IssuedAt);

            var expectedHmac = SessionKeyDerivation.ComputeServerConfirmation(
                client.EffectiveSessionKey(response),
                client.TranscriptHash,
                response.ServerNonce);

            Assert.Equal(expectedHmac, response.Hmac);
            Assert.Single(harness.Gpg.VerifiedData);
            Assert.Equal(client.Handshake, harness.Gpg.VerifiedData[0]);
            Assert.Equal(TestData.Fingerprint, harness.Gpg.LastExpectedFingerprint);
            Assert.Equal(1, harness.Service.ActiveSessionCount);
        }

        [Fact]
        public async Task ServerSigningFingerprintSignsCanonicalResponse()
        {
            var options = new SessionServiceOptions
            {
                NodeName = TestData.NodeName,
                ServerSigningFingerprint = TestData.Fingerprint
            };

            var harness = CreateHarness(options: options);
            harness.Gpg.Signature = [0xAA, 0xBB, 0xCC];
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;

            var result = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.True(result.Success, result.Failure.ToString());
            Assert.Equal(harness.Gpg.Signature, result.Response!.Signature);
            Assert.Single(harness.Gpg.SignedData);

            var expectedSignedBytes = SessionCanonicalizer.BuildResponseBytes(
                result.Response,
                client.TranscriptHash);

            Assert.Equal(expectedSignedBytes, harness.Gpg.SignedData[0]);
        }

        [Fact]
        public async Task ServerSigningFailureRejectsSession()
        {
            var options = new SessionServiceOptions
            {
                NodeName = TestData.NodeName,
                ServerSigningFingerprint = TestData.Fingerprint
            };

            var harness = CreateHarness(options: options);
            harness.Gpg.SignSucceeds = false;
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;

            var result = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.SigningFailed, result.Failure);
            Assert.Equal(0, harness.Service.ActiveSessionCount);
        }

        [Fact]
        public async Task RequestEnvelopeRoundTripsAndEnforcesStrictCounters()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;
            var created = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);
            Assert.True(created.Success);

            var firstBody = Encoding.UTF8.GetBytes("{\"state\":true}");
            var first = TestData.CreateEnvelope(client.RequestKey(created.Response!), client.SessionId, 0, "req-0", firstBody);

            var opened = harness.Service.OpenRequest(client.SessionId, first, "POST", "/v1/state");
            Assert.True(opened.Success, opened.Failure.ToString());
            Assert.Equal(firstBody, opened.Plaintext);
            Assert.Equal(TrustRole.Admin, opened.Role);
            Assert.Equal(TestData.ClientIdentity, opened.Identity);

            var replayed = harness.Service.OpenRequest(client.SessionId, first, "POST", "/v1/state");
            Assert.False(replayed.Success);
            Assert.Equal(SessionFailureReason.CounterRejected, replayed.Failure);

            var second = TestData.CreateEnvelope(client.RequestKey(created.Response!), client.SessionId, 1, "req-1", [1, 2, 3]);
            var tamperedEnvelope = CloneEnvelope(second);
            tamperedEnvelope.Tag[0] ^= 0xFF;
            var tampered = harness.Service.OpenRequest(client.SessionId, tamperedEnvelope, "POST", "/v1/state");
            Assert.False(tampered.Success);
            Assert.Equal(SessionFailureReason.DecryptionFailed, tampered.Failure);

            var openedSecond = harness.Service.OpenRequest(client.SessionId, second, "POST", "/v1/state");
            Assert.True(openedSecond.Success, openedSecond.Failure.ToString());
            Assert.Equal(1, openedSecond.Counter);

            var skipped = TestData.CreateEnvelope(client.RequestKey(created.Response!), client.SessionId, 3, "req-3", [1]);
            var skippedResult = harness.Service.OpenRequest(client.SessionId, skipped, "POST", "/v1/state");
            Assert.False(skippedResult.Success);
            Assert.Equal(SessionFailureReason.CounterRejected, skippedResult.Failure);
        }

        [Fact]
        public async Task ResponseSealUsesIncrementingServerCounters()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;
            var created = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);
            Assert.True(created.Success);

            var firstPlaintext = Encoding.UTF8.GetBytes("{\"ok\":true}");
            var first = harness.Service.SealResponse(
                client.SessionId,
                firstPlaintext,
                "req-0",
                "POST",
                "/v1/state");

            Assert.True(first.Success, first.Failure.ToString());
            Assert.NotNull(first.Envelope);
            Assert.Equal(0, first.Envelope!.Counter);
            Assert.Equal("req-0", first.Envelope.RequestId);
            Assert.Equal(
                firstPlaintext,
                TestData.DecryptEnvelope(
                    client.ResponseKey(created.Response!),
                    EnvelopeDirection.ServerToClient,
                    client.SessionId,
                    first.Envelope));

            var second = harness.Service.SealResponse(
                client.SessionId,
                new byte[] { 0x42 },
                "req-1",
                "POST",
                "/v1/state");

            Assert.True(second.Success);
            Assert.Equal(1, second.Envelope!.Counter);
        }

        [Fact]
        public async Task EnvelopeValidationRejectsWrongSessionAndTamperedContext()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;
            var created = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            var envelope = TestData.CreateEnvelope(client.RequestKey(created.Response!), client.SessionId, 0, "req-0", [1, 2, 3]);

            var wrongSid = new EncryptedEnvelope
            {
                V = envelope.V,
                Sid = Dn42Daemon.Contracts.Encoding.Base64Url.Encode(TestData.SessionId(0x70)),
                Counter = envelope.Counter,
                RequestId = envelope.RequestId,
                Ciphertext = envelope.Ciphertext,
                Tag = envelope.Tag
            };

            var sidResult = harness.Service.OpenRequest(client.SessionId, wrongSid, "POST", "/v1/state");
            Assert.Equal(SessionFailureReason.EnvelopeInvalid, sidResult.Failure);

            var wrongPath = harness.Service.OpenRequest(client.SessionId, envelope, "POST", "/v1/other");
            Assert.Equal(SessionFailureReason.DecryptionFailed, wrongPath.Failure);

            var wrongMethod = harness.Service.OpenRequest(client.SessionId, envelope, "PUT", "/v1/state");
            Assert.Equal(SessionFailureReason.DecryptionFailed, wrongMethod.Failure);

            var wrongRequestId = new EncryptedEnvelope
            {
                V = envelope.V,
                Sid = envelope.Sid,
                Counter = envelope.Counter,
                RequestId = "req-other",
                Ciphertext = envelope.Ciphertext,
                Tag = envelope.Tag
            };

            var requestIdResult = harness.Service.OpenRequest(
                client.SessionId,
                wrongRequestId,
                "POST",
                "/v1/state");

            Assert.Equal(SessionFailureReason.DecryptionFailed, requestIdResult.Failure);

            var valid = harness.Service.OpenRequest(client.SessionId, envelope, "POST", "/v1/state");
            Assert.True(valid.Success, valid.Failure.ToString());
        }

        [Fact]
        public async Task UnknownExpiredAndIdleSessionsAreRejected()
        {
            var options = new SessionServiceOptions
            {
                NodeName = TestData.NodeName,
                IdleTimeout = TimeSpan.FromMinutes(1),
                MaxLifetime = TimeSpan.FromMinutes(10)
            };

            var harness = CreateHarness(options: options);
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;
            var created = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            var unknown = harness.Service.Lookup(TestData.SessionId(0x70));
            Assert.False(unknown.Success);
            Assert.Equal(SessionFailureReason.UnknownSession, unknown.Failure);

            var invalid = harness.Service.Lookup([1, 2, 3]);
            Assert.Equal(SessionFailureReason.InvalidRequest, invalid.Failure);

            var found = harness.Service.Lookup(client.SessionId);
            Assert.True(found.Success);
            Assert.Equal(TrustRole.Admin, found.Role);
            Assert.Equal(TestData.ClientIdentity, found.Identity);

            harness.Time.Advance(TimeSpan.FromSeconds(61));

            var idle = harness.Service.Lookup(client.SessionId);
            Assert.False(idle.Success);
            Assert.Equal(SessionFailureReason.SessionExpired, idle.Failure);
            Assert.Equal(0, harness.Service.ActiveSessionCount);

            var envelope = TestData.CreateEnvelope(client.RequestKey(created.Response!), client.SessionId, 0, "req-0", [1]);
            var opened = harness.Service.OpenRequest(client.SessionId, envelope, "POST", "/v1/state");
            Assert.Equal(SessionFailureReason.UnknownSession, opened.Failure);
        }

        [Fact]
        public async Task MaxLifetimeExpiresSession()
        {
            var options = new SessionServiceOptions
            {
                NodeName = TestData.NodeName,
                IdleTimeout = TimeSpan.FromHours(1),
                MaxLifetime = TimeSpan.FromMinutes(10)
            };

            var harness = CreateHarness(options: options);
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;
            await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            harness.Time.Advance(TimeSpan.FromMinutes(11));

            var lookup = harness.Service.Lookup(client.SessionId);
            Assert.False(lookup.Success);
            Assert.Equal(SessionFailureReason.SessionExpired, lookup.Failure);
        }

        [Fact]
        public async Task TrustVersionChangeInvalidatesSession()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;
            var created = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            harness.Trust.Version = "trust-v2";

            var envelope = TestData.CreateEnvelope(client.RequestKey(created.Response!), client.SessionId, 0, "req-0", [1]);
            var opened = harness.Service.OpenRequest(client.SessionId, envelope, "POST", "/v1/state");

            Assert.False(opened.Success);
            Assert.Equal(SessionFailureReason.TrustChanged, opened.Failure);
            Assert.Equal(0, harness.Service.ActiveSessionCount);
        }

        [Fact]
        public async Task RevokeAndRevokeAllRemoveSessions()
        {
            var harness = CreateHarness();
            var first = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = first.PayloadBytes;
            await harness.Service.CreateSessionAsync(first.Request, CancellationToken.None);

            var second = TestData.CreateHandshake(sessionId: TestData.SessionId(0x60));
            harness.Gpg.DecryptOutput = second.PayloadBytes;
            await harness.Service.CreateSessionAsync(second.Request, CancellationToken.None);

            Assert.Equal(2, harness.Service.ActiveSessionCount);
            Assert.True(harness.Service.Revoke(first.SessionId));
            Assert.False(harness.Service.Revoke(first.SessionId));
            Assert.Equal(1, harness.Service.ActiveSessionCount);

            harness.Service.RevokeAll();
            Assert.Equal(0, harness.Service.ActiveSessionCount);
        }

        [Fact]
        public async Task ReplayedHandshakeIsRejected()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;

            var first = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);
            var second = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.True(first.Success);
            Assert.False(second.Success);
            Assert.Equal(SessionFailureReason.ReplayDetected, second.Failure);
        }

        [Fact]
        public async Task TrustChangeDuringHandshakeRejectsSession()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;
            harness.Gpg.VerifyCallback = () => harness.Trust.Version = "trust-v2";

            var result = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.TrustChanged, result.Failure);
            Assert.Equal(0, harness.Service.ActiveSessionCount);
        }

        [Fact]
        public async Task ReplayedSignatureWithDifferentSessionIdIsRejected()
        {
            var harness = CreateHarness();
            var first = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = first.PayloadBytes;
            await harness.Service.CreateSessionAsync(first.Request, CancellationToken.None);

            var second = TestData.CreateHandshake(sessionId: TestData.SessionId(0x60));
            harness.Gpg.DecryptOutput = second.PayloadBytes;
            var replayedSignature = CopyRequest(second.Request, signature: first.Request.Signature);

            var result = await harness.Service.CreateSessionAsync(replayedSignature, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.ReplayDetected, result.Failure);
        }

        [Fact]
        public async Task NullRequestCollectionsAreRejectedWithoutThrowing()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            var request = new SessionRequest
            {
                V = ProtocolConstants.Version,
                AuthMethod = AuthenticationMethod.OpenPgp,
                ClientIdentity = TestData.ClientIdentity,
                SessionId = client.SessionId,
                ClientNonce = client.ClientNonce,
                IssuedAt = client.Request.IssuedAt,
                ExpiresAt = client.Request.ExpiresAt,
                EncryptedSessionKey = client.PayloadBytes,
                Signature = null!
            };

            var result = await harness.Service.CreateSessionAsync(request, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.InvalidRequest, result.Failure);
        }

        [Fact]
        public async Task NullEnvelopeFieldsAreRejectedWithoutThrowing()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;
            await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            var envelope = new EncryptedEnvelope
            {
                V = ProtocolConstants.Version,
                Sid = Dn42Daemon.Contracts.Encoding.Base64Url.Encode(client.SessionId),
                Counter = 0,
                RequestId = "req-0",
                Ciphertext = [1, 2, 3],
                Tag = null!
            };

            var result = harness.Service.OpenRequest(client.SessionId, envelope, "POST", "/v1/state");

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.EnvelopeInvalid, result.Failure);
        }

        [Fact]
        public async Task ReusedSessionIdIsRejected()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;
            await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            var reused = TestData.CreateHandshake(
                sessionId: client.SessionId,
                issuedOffsetSeconds: -5);

            harness.Gpg.DecryptOutput = reused.PayloadBytes;
            var result = await harness.Service.CreateSessionAsync(reused.Request, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.ReplayDetected, result.Failure);
        }

        [Theory]
        [InlineData(-300, 60, SessionFailureReason.RequestExpired)]
        [InlineData(120, 60, SessionFailureReason.RequestNotYetValid)]
        [InlineData(-10, 121, SessionFailureReason.HandshakeLifetimeExceeded)]
        public async Task HandshakeTimeWindowIsValidated(
            long issuedOffsetSeconds,
            long lifetimeSeconds,
            SessionFailureReason expected)
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake(
                issuedOffsetSeconds: issuedOffsetSeconds,
                lifetimeSeconds: lifetimeSeconds);

            harness.Gpg.DecryptOutput = client.PayloadBytes;
            var result = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(expected, result.Failure);
        }

        [Fact]
        public async Task InvalidSignatureIsRejected()
        {
            var harness = CreateHarness();
            harness.Gpg.VerifySucceeds = false;
            var client = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = client.PayloadBytes;

            var result = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.SignatureInvalid, result.Failure);
            Assert.Equal(0, harness.Gpg.DecryptCallCount);
        }

        [Fact]
        public async Task UntrustedIdentityIsRejected()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake(identity: "nobody@example.dn42");
            harness.Gpg.DecryptOutput = client.PayloadBytes;

            var result = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.UntrustedIdentity, result.Failure);
            Assert.Equal(0, harness.Gpg.VerifyCallCount);
        }

        [Fact]
        public async Task UnsupportedVersionAndAuthMethodAreRejected()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();

            var wrongVersion = CopyRequest(client.Request, version: 2);
            var versionResult = await harness.Service.CreateSessionAsync(wrongVersion, CancellationToken.None);
            Assert.Equal(SessionFailureReason.UnsupportedVersion, versionResult.Failure);

            var wrongMethod = CopyRequest(client.Request, method: (AuthenticationMethod)99);
            var methodResult = await harness.Service.CreateSessionAsync(wrongMethod, CancellationToken.None);
            Assert.Equal(SessionFailureReason.UnsupportedAuthMethod, methodResult.Failure);
        }

        [Fact]
        public async Task MissingClientEphemeralKeyIsRejected()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();
            var request = new SessionRequest
            {
                V = client.Request.V,
                AuthMethod = client.Request.AuthMethod,
                ClientIdentity = client.Request.ClientIdentity,
                SessionId = client.Request.SessionId,
                ClientNonce = client.Request.ClientNonce,
                IssuedAt = client.Request.IssuedAt,
                ExpiresAt = client.Request.ExpiresAt,
                EncryptedSessionKey = client.Request.EncryptedSessionKey,
                ClientEphemeralPublicKey = [],
                Signature = client.Request.Signature
            };

            var result = await harness.Service.CreateSessionAsync(request, TestContext.Current.CancellationToken);

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.InvalidRequest, result.Failure);
            Assert.Equal(0, harness.Service.ActiveSessionCount);
        }

        [Fact]
        public async Task PayloadDecryptFailureIsRejected()
        {
            var harness = CreateHarness();
            harness.Gpg.DecryptSucceeds = false;
            var client = TestData.CreateHandshake();

            var result = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.PayloadDecryptFailed, result.Failure);
        }

        [Fact]
        public async Task PayloadMismatchAndInvalidPayloadAreRejected()
        {
            var harness = CreateHarness();
            var client = TestData.CreateHandshake();

            var wrongIdentity = TestData.CopyPayload(client.Payload, identity: "mallory@example.dn42");
            var identityResult = await CreateWithPayloadAsync(harness, client, wrongIdentity);
            Assert.Equal(SessionFailureReason.PayloadMismatch, identityResult.Failure);

            var wrongNode = TestData.CopyPayload(client.Payload, nodeName: "cn9");
            var nodeResult = await CreateWithPayloadAsync(harness, client, wrongNode);
            Assert.Equal(SessionFailureReason.PayloadMismatch, nodeResult.Failure);

            var wrongNonce = TestData.CopyPayload(client.Payload, clientNonce: TestData.Nonce(0x80));
            var nonceResult = await CreateWithPayloadAsync(harness, client, wrongNonce);
            Assert.Equal(SessionFailureReason.PayloadMismatch, nonceResult.Failure);

            var shortKey = TestData.CopyPayload(client.Payload, sessionKey: new byte[16]);
            var shortKeyResult = await CreateWithPayloadAsync(harness, client, shortKey);
            Assert.Equal(SessionFailureReason.PayloadInvalid, shortKeyResult.Failure);

            var zeroKey = TestData.CopyPayload(client.Payload, sessionKey: new byte[32]);
            var zeroKeyResult = await CreateWithPayloadAsync(harness, client, zeroKey);
            Assert.Equal(SessionFailureReason.PayloadInvalid, zeroKeyResult.Failure);

            var wrongVersion = TestData.CopyPayload(client.Payload, version: 2);
            var versionResult = await CreateWithPayloadAsync(harness, client, wrongVersion);
            Assert.Equal(SessionFailureReason.PayloadInvalid, versionResult.Failure);
        }

        [Fact]
        public async Task MaxSessionsIsEnforced()
        {
            var options = new SessionServiceOptions
            {
                NodeName = TestData.NodeName,
                MaxSessions = 1
            };

            var harness = CreateHarness(options: options);
            var first = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = first.PayloadBytes;
            await harness.Service.CreateSessionAsync(first.Request, CancellationToken.None);

            var second = TestData.CreateHandshake(sessionId: TestData.SessionId(0x60));
            harness.Gpg.DecryptOutput = second.PayloadBytes;
            var result = await harness.Service.CreateSessionAsync(second.Request, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal(SessionFailureReason.TooManySessions, result.Failure);
        }

        [Fact]
        public async Task SshHandshakeUsesAllowedSignersAndPrincipal()
        {
            var harness = CreateHarness(AuthenticationMethod.Ssh);
            var client = TestData.CreateHandshake(method: AuthenticationMethod.Ssh);

            var result = await harness.Service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.True(result.Success, result.Failure.ToString());
            Assert.Equal(0, harness.Gpg.DecryptCallCount);
            Assert.Equal(1, harness.Ssh.VerifyCallCount);
            Assert.Equal(TestData.ClientIdentity, harness.Ssh.LastPrincipal);
            Assert.Equal("dn42-daemon", harness.Ssh.LastNamespace);
            Assert.Equal(client.Handshake, harness.Ssh.LastData);
            Assert.Equal("SHA256:0123456789ABCDEF0123456789ABCDEF0123456789AB", harness.Ssh.LastExpectedFingerprint);
            Assert.Contains(TestData.SshPublicKey, harness.Ssh.LastAllowedSigners!, StringComparison.Ordinal);
            Assert.StartsWith(
                TestData.ClientIdentity + " ",
                harness.Ssh.LastAllowedSigners!,
                StringComparison.Ordinal);
        }

        [Fact]
        public async Task SshIdentityWithWhitespaceUsesWildcardPrincipal()
        {
            var trust = new FakeTrustStore();
            const string PrincipalName = "alice smith";
            trust.AddEntry(
                new Contracts.Protocol.TrustEntry
                {
                    Name = "Alice",
                    Method = AuthenticationMethod.Ssh,
                    Identity = PrincipalName,
                    Role = TrustRole.Admin,
                    Fingerprint = "SHA256:0123456789ABCDEF0123456789ABCDEF0123456789AB",
                    AddedAt = TestData.DefaultNow
                },
                TestData.SshPublicKey);

            var ssh = new FakeSshKeygenService
            {
                Fingerprint = "SHA256:0123456789ABCDEF0123456789ABCDEF0123456789AB"
            };

            var service = new SessionService(
                trust,
                new FakeGpgService(),
                ssh,
                new SessionServiceOptions { NodeName = TestData.NodeName },
                new ManualTimeProvider(TestData.DefaultNow));

            var client = TestData.CreateHandshake(method: AuthenticationMethod.Ssh, identity: PrincipalName);
            var result = await service.CreateSessionAsync(client.Request, CancellationToken.None);

            Assert.True(result.Success, result.Failure.ToString());
            Assert.StartsWith("* ", ssh.LastAllowedSigners!, StringComparison.Ordinal);
            Assert.Equal(PrincipalName, ssh.LastPrincipal);
        }

        [Fact]
        public async Task SshMissingPublicKeyOrBadSignatureIsRejected()
        {
            var missingKeyTrust = new FakeTrustStore();
            missingKeyTrust.AddEntry(new TrustEntry
            {
                Name = "Alice",
                Method = AuthenticationMethod.Ssh,
                Identity = TestData.ClientIdentity,
                Role = TrustRole.ReadOnly,
                Fingerprint = "SHA256:0123456789ABCDEF0123456789ABCDEF0123456789AB",
                AddedAt = TestData.DefaultNow
            });

            var missingKeyService = new SessionService(
                missingKeyTrust,
                new FakeGpgService(),
                new FakeSshKeygenService(),
                new SessionServiceOptions { NodeName = TestData.NodeName },
                new ManualTimeProvider(TestData.DefaultNow));

            var client = TestData.CreateHandshake(method: AuthenticationMethod.Ssh);
            var missingKey = await missingKeyService.CreateSessionAsync(client.Request, CancellationToken.None);
            Assert.Equal(SessionFailureReason.UntrustedIdentity, missingKey.Failure);

            var badSignatureTrust = new FakeTrustStore();
            badSignatureTrust.AddEntry(
                new TrustEntry
                {
                    Name = "Alice",
                    Method = AuthenticationMethod.Ssh,
                    Identity = TestData.ClientIdentity,
                    Role = TrustRole.ReadOnly,
                    Fingerprint = "SHA256:0123456789ABCDEF0123456789ABCDEF0123456789AB",
                    AddedAt = TestData.DefaultNow
                },
                TestData.SshPublicKey);

            var ssh = new FakeSshKeygenService { VerifySucceeds = false };
            var badSignatureService = new SessionService(
                badSignatureTrust,
                new FakeGpgService(),
                ssh,
                new SessionServiceOptions { NodeName = TestData.NodeName },
                new ManualTimeProvider(TestData.DefaultNow));

            var signature = await badSignatureService.CreateSessionAsync(client.Request, CancellationToken.None);
            Assert.Equal(SessionFailureReason.SignatureInvalid, signature.Failure);
        }

        [Fact]
        public async Task SessionServiceRejectsInvalidOptions()
        {
            var trust = new FakeTrustStore();
            var gpg = new FakeGpgService();
            var ssh = new FakeSshKeygenService();

            Assert.Throws<ArgumentException>(() => new SessionService(
                trust,
                gpg,
                ssh,
                new SessionServiceOptions { NodeName = " " },
                new ManualTimeProvider(TestData.DefaultNow)));

            Assert.Throws<ArgumentException>(() => new SessionService(
                trust,
                gpg,
                ssh,
                new SessionServiceOptions
                {
                    NodeName = TestData.NodeName,
                    MaxHandshakeLifetime = TimeSpan.FromSeconds(121)
                },
                new ManualTimeProvider(TestData.DefaultNow)));
        }

        private static async Task<SessionCreationResult> CreateWithPayloadAsync(
            SessionHarness harness,
            ClientHandshake client,
            Dn42Daemon.Contracts.Protocol.SessionKeyPayload payload)
        {
            var payloadBytes = TestData.SerializePayload(payload);
            harness.Gpg.DecryptOutput = payloadBytes;

            var request = new SessionRequest
            {
                V = client.Request.V,
                AuthMethod = client.Request.AuthMethod,
                ClientIdentity = client.Request.ClientIdentity,
                SessionId = client.Request.SessionId,
                ClientNonce = client.Request.ClientNonce,
                IssuedAt = client.Request.IssuedAt,
                ExpiresAt = client.Request.ExpiresAt,
                EncryptedSessionKey = payloadBytes,
                ClientEphemeralPublicKey = client.Request.ClientEphemeralPublicKey,
                Signature = []
            };

            request = CopyRequest(
                request,
                signature: TestData.BuildHandshake(request));

            return await harness.Service.CreateSessionAsync(request, CancellationToken.None);
        }

        private static SessionRequest CopyRequest(
            SessionRequest request,
            int? version = null,
            AuthenticationMethod? method = null,
            byte[]? signature = null)
        {
            return new SessionRequest
            {
                V = version ?? request.V,
                AuthMethod = method ?? request.AuthMethod,
                ClientIdentity = request.ClientIdentity,
                SessionId = request.SessionId,
                ClientNonce = request.ClientNonce,
                IssuedAt = request.IssuedAt,
                ExpiresAt = request.ExpiresAt,
                EncryptedSessionKey = request.EncryptedSessionKey,
                ClientEphemeralPublicKey = request.ClientEphemeralPublicKey,
                Signature = signature ?? request.Signature
            };
        }

        private static EncryptedEnvelope CloneEnvelope(EncryptedEnvelope envelope)
        {
            return new EncryptedEnvelope
            {
                V = envelope.V,
                Sid = envelope.Sid,
                Counter = envelope.Counter,
                RequestId = envelope.RequestId,
                Ciphertext = envelope.Ciphertext,
                Tag = (byte[])envelope.Tag.Clone()
            };
        }

        private static SessionHarness CreateHarness(
            AuthenticationMethod method = AuthenticationMethod.OpenPgp,
            SessionServiceOptions? options = null,
            bool addTrust = true,
            bool includeSshKey = true)
        {
            var harness = new SessionHarness(options);
            if (addTrust)
            {
                if (method == AuthenticationMethod.OpenPgp)
                {
                    harness.Trust.AddEntry(new TrustEntry
                    {
                        Name = "Alice",
                        Method = AuthenticationMethod.OpenPgp,
                        Identity = TestData.ClientIdentity,
                        Role = TrustRole.Admin,
                        Fingerprint = TestData.Fingerprint,
                        AddedAt = TestData.DefaultNow
                    });
                }
                else
                {
                    harness.Trust.AddEntry(
                        new TrustEntry
                        {
                            Name = "Alice",
                            Method = AuthenticationMethod.Ssh,
                            Identity = TestData.ClientIdentity,
                            Role = TrustRole.Admin,
                            Fingerprint = "SHA256:0123456789ABCDEF0123456789ABCDEF0123456789AB",
                            AddedAt = TestData.DefaultNow
                        },
                        includeSshKey ? TestData.SshPublicKey : null);
                }
            }

            return harness;
        }

        [Fact]
        public async Task RefreshTrustVersionKeepsOnlyTheActingSessionUsable()
        {
            var harness = CreateHarness();
            var acting = TestData.CreateHandshake();
            harness.Gpg.DecryptOutput = acting.PayloadBytes;
            var actingSession = await harness.Service.CreateSessionAsync(acting.Request, CancellationToken.None);
            Assert.True(actingSession.Success);

            var other = TestData.CreateHandshake(
                sessionId: TestData.SessionId(0x50),
                clientNonce: TestData.Nonce(0x60));
            harness.Gpg.DecryptOutput = other.PayloadBytes;
            var otherSession = await harness.Service.CreateSessionAsync(other.Request, CancellationToken.None);
            Assert.True(otherSession.Success);

            // Mutating the trust store bumps the version; without a refresh every session would be
            // rejected on its next request, including the one that performed the mutation.
            harness.Trust.Version = "trust-v2";

            Assert.True(harness.Service.RefreshTrustVersion(acting.Request.SessionId));
            Assert.True(harness.Service.Lookup(acting.Request.SessionId).Success);

            var otherLookup = harness.Service.Lookup(other.Request.SessionId);
            Assert.False(otherLookup.Success);
            Assert.Equal(SessionFailureReason.TrustChanged, otherLookup.Failure);

            Assert.False(harness.Service.RefreshTrustVersion(System.Security.Cryptography.RandomNumberGenerator.GetBytes(ProtocolConstants.SessionIdBytes)));
            Assert.False(harness.Service.RefreshTrustVersion([1, 2, 3]));
        }

        private sealed class SessionHarness
        {
            public SessionHarness(SessionServiceOptions? options)
            {
                Options = options ?? new SessionServiceOptions { NodeName = TestData.NodeName };
                Time = new ManualTimeProvider(TestData.DefaultNow);
                Service = new SessionService(Trust, Gpg, Ssh, Options, Time);
            }

            public FakeTrustStore Trust { get; } = new();

            public FakeGpgService Gpg { get; } = new();

            public FakeSshKeygenService Ssh { get; } = new();

            public ManualTimeProvider Time { get; }

            public SessionServiceOptions Options { get; }

            public SessionService Service { get; }
        }
    }
}
