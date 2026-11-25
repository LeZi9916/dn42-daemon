using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Gpg;
using Dn42Daemon.Security.Protocol;
using Dn42Daemon.Security.Sessions;
using Dn42Daemon.Security.Tests.TestSupport;
using Dn42Daemon.Security.Trust;
using System.Text;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    /// <summary>
    /// End-to-end handshakes using the real gpg and ssh-keygen tools. Tests are skipped when the
    /// tools or a usable temporary key cannot be created.
    /// </summary>
    public sealed class SessionServiceCryptoIntegrationTests :
        IClassFixture<GpgTestEnvironment>,
        IClassFixture<SshTestEnvironment>
    {
        /// <summary>
        /// Stores the _gpgEnvironment value used by tests.
        /// </summary>
        private readonly GpgTestEnvironment _gpgEnvironment;
        /// <summary>
        /// Stores the _sshEnvironment value used by tests.
        /// </summary>
        private readonly SshTestEnvironment _sshEnvironment;

        /// <summary>
        /// Initializes a new instance of the SessionServiceCryptoIntegrationTests class.
        /// </summary>
        /// <param name="gpgEnvironment">The gpg environment.</param>
        /// <param name="sshEnvironment">The ssh environment.</param>
        public SessionServiceCryptoIntegrationTests(
            GpgTestEnvironment gpgEnvironment,
            SshTestEnvironment sshEnvironment)
        {
            _gpgEnvironment = gpgEnvironment;
            _sshEnvironment = sshEnvironment;
        }

        /// <summary>
        /// Real open pgp handshake creates usable session.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RealOpenPgpHandshakeCreatesUsableSession()
        {
            Assert.SkipUnless(_gpgEnvironment.Available, "gpg is not available in this environment.");

            using var directory = new TestDirectory();
            using var trustStore = new TrustStore(directory.Path);
            await trustStore.LoadAsync(CancellationToken.None);
            await trustStore.AddAsync(
                new TrustEntry
                {
                    Name = "Alice",
                    Method = AuthenticationMethod.OpenPgp,
                    Identity = TestData.ClientIdentity,
                    Role = TrustRole.Admin,
                    Fingerprint = _gpgEnvironment.Fingerprint,
                    AddedAt = DateTimeOffset.UtcNow
                },
                null,
                CancellationToken.None);

            var now = DateTimeOffset.UtcNow;
            var client = TestData.CreateHandshake(now: now, signer: _ => []);

            var payload = TestData.CreatePayload(
                client.SessionId,
                client.ClientNonce,
                client.SessionKey,
                client.Identity,
                client.NodeName,
                client.Request.IssuedAt,
                client.Request.ExpiresAt);

            var payloadBytes = TestData.SerializePayload(payload);
            var ciphertext = _gpgEnvironment.Encrypt(payloadBytes);

            var unsigned = new SessionRequest
            {
                V = ProtocolConstants.Version,
                AuthMethod = client.Method,
                ClientIdentity = client.Identity,
                SessionId = client.SessionId,
                ClientNonce = client.ClientNonce,
                IssuedAt = client.Request.IssuedAt,
                ExpiresAt = client.Request.ExpiresAt,
                EncryptedSessionKey = ciphertext,
                ClientEphemeralPublicKey = client.Request.ClientEphemeralPublicKey,
                Signature = []
            };

            var handshake = TestData.BuildHandshake(unsigned, client.NodeName);
            var signature = await _gpgEnvironment.Service.SignDetachedAsync(
                handshake,
                _gpgEnvironment.Fingerprint,
                CancellationToken.None);

            Assert.True(signature.Success, signature.Failure.ToString());

            var request = new SessionRequest
            {
                V = unsigned.V,
                AuthMethod = unsigned.AuthMethod,
                ClientIdentity = unsigned.ClientIdentity,
                SessionId = unsigned.SessionId,
                ClientNonce = unsigned.ClientNonce,
                IssuedAt = unsigned.IssuedAt,
                ExpiresAt = unsigned.ExpiresAt,
                EncryptedSessionKey = unsigned.EncryptedSessionKey,
                ClientEphemeralPublicKey = unsigned.ClientEphemeralPublicKey,
                Signature = signature.Data
            };

            var service = new SessionService(
                trustStore,
                _gpgEnvironment.Service,
                new FakeSshKeygenService(),
                new SessionServiceOptions { NodeName = TestData.NodeName },
                TimeProvider.System);

            var result = await service.CreateSessionAsync(request, CancellationToken.None);

            Assert.True(result.Success, result.Failure.ToString());
            Assert.NotNull(result.Response);

            var transcriptHash = SessionCanonicalizer.ComputeTranscriptHash(handshake);
            var expectedHmac = SessionKeyDerivation.ComputeServerConfirmation(
                client.EffectiveSessionKey(result.Response!),
                transcriptHash,
                result.Response!.ServerNonce);

            Assert.Equal(expectedHmac, result.Response.Hmac);

            var requestKey = SessionKeyDerivation.DeriveRequestKey(
                client.EffectiveSessionKey(result.Response!),
                transcriptHash);
            var body = Encoding.UTF8.GetBytes("{\"command\":\"state\"}");
            var envelope = TestData.CreateEnvelope(requestKey, client.SessionId, 0, "req-0", body);

            var opened = service.OpenRequest(client.SessionId, envelope, "POST", "/v1/state");
            Assert.True(opened.Success, opened.Failure.ToString());
            Assert.Equal(body, opened.Plaintext);
        }

        /// <summary>
        /// Real ssh handshake creates usable session.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RealSshHandshakeCreatesUsableSession()
        {
            Assert.SkipUnless(_sshEnvironment.Available, "ssh-keygen is not available in this environment.");

            using var directory = new TestDirectory();
            using var trustStore = new TrustStore(directory.Path);
            await trustStore.LoadAsync(CancellationToken.None);

            var added = await trustStore.AddAsync(
                new TrustEntry
                {
                    Name = "Alice",
                    Method = AuthenticationMethod.Ssh,
                    Identity = TestData.ClientIdentity,
                    Role = TrustRole.ReadOnly,
                    Fingerprint = null,
                    AddedAt = DateTimeOffset.UtcNow
                },
                _sshEnvironment.PublicKey,
                CancellationToken.None);

            Assert.True(added.Success, added.Failure.ToString());

            var now = DateTimeOffset.UtcNow;
            var client = TestData.CreateHandshake(
                method: AuthenticationMethod.Ssh,
                now: now,
                signer: _ => []);

            var payload = TestData.CreatePayload(
                client.SessionId,
                client.ClientNonce,
                client.SessionKey,
                client.Identity,
                client.NodeName,
                client.Request.IssuedAt,
                client.Request.ExpiresAt);

            var payloadBytes = TestData.SerializePayload(payload);

            var unsigned = new SessionRequest
            {
                V = ProtocolConstants.Version,
                AuthMethod = AuthenticationMethod.Ssh,
                ClientIdentity = client.Identity,
                SessionId = client.SessionId,
                ClientNonce = client.ClientNonce,
                IssuedAt = client.Request.IssuedAt,
                ExpiresAt = client.Request.ExpiresAt,
                EncryptedSessionKey = payloadBytes,
                ClientEphemeralPublicKey = client.Request.ClientEphemeralPublicKey,
                Signature = []
            };

            var handshake = TestData.BuildHandshake(unsigned, client.NodeName);
            var signature = await _sshEnvironment.Service.SignDetachedAsync(
                _sshEnvironment.PrivateKeyPath,
                "dn42-daemon",
                handshake,
                CancellationToken.None);

            Assert.True(signature.Success, signature.Failure.ToString());

            var request = new SessionRequest
            {
                V = unsigned.V,
                AuthMethod = unsigned.AuthMethod,
                ClientIdentity = unsigned.ClientIdentity,
                SessionId = unsigned.SessionId,
                ClientNonce = unsigned.ClientNonce,
                IssuedAt = unsigned.IssuedAt,
                ExpiresAt = unsigned.ExpiresAt,
                EncryptedSessionKey = unsigned.EncryptedSessionKey,
                ClientEphemeralPublicKey = unsigned.ClientEphemeralPublicKey,
                Signature = signature.Signature
            };

            var service = new SessionService(
                trustStore,
                new FakeGpgService(),
                _sshEnvironment.Service,
                new SessionServiceOptions { NodeName = TestData.NodeName },
                TimeProvider.System);

            var result = await service.CreateSessionAsync(request, CancellationToken.None);

            Assert.True(result.Success, result.Failure.ToString());
            Assert.Equal(TrustRole.ReadOnly, result.Role);
        }
    }
}
