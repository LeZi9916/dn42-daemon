using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Gpg;
using Dn42Daemon.Security.Protocol;
using Dn42Daemon.Security.Sessions;
using Dn42Daemon.Security.Tests.TestSupport;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    /// <summary>
    /// Contains unit tests for session forward secrecy.
    /// </summary>
    public sealed class SessionForwardSecrecyTests
    {
        /// <summary>
        /// Ephemeral x25519 handshake produces unique session keys.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task EphemeralX25519HandshakeProducesUniqueSessionKeys()
        {
            var client = TestData.CreateHandshake();
            var ephemeral = X25519.GenerateKeyPair();
            var unsigned = new SessionRequest
            {
                V = client.Request.V,
                AuthMethod = client.Request.AuthMethod,
                ClientIdentity = client.Request.ClientIdentity,
                SessionId = client.Request.SessionId,
                ClientNonce = client.Request.ClientNonce,
                IssuedAt = client.Request.IssuedAt,
                ExpiresAt = client.Request.ExpiresAt,
                EncryptedSessionKey = client.Request.EncryptedSessionKey,
                ClientEphemeralPublicKey = ephemeral.PublicKey
            };
            var handshake = SessionCanonicalizer.BuildHandshakeBytes(unsigned, TestData.NodeName);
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
                Signature = handshake
            };

            var trust = new FakeTrustStore();
            trust.AddEntry(new TrustEntry
            {
                Name = "Alice",
                Method = AuthenticationMethod.OpenPgp,
                Identity = TestData.ClientIdentity,
                Role = TrustRole.Admin,
                Fingerprint = TestData.Fingerprint,
                AddedAt = TestData.DefaultNow
            });
            var gpg = new FakeGpgService { DecryptOutput = client.PayloadBytes };
            var service = new SessionService(
                trust,
                gpg,
                new FakeSshKeygenService(),
                new SessionServiceOptions { NodeName = TestData.NodeName },
                new ManualTimeProvider(TestData.DefaultNow));

            var result = await service.CreateSessionAsync(request, TestContext.Current.CancellationToken);
            Assert.True(result.Success, result.Failure.ToString());
            Assert.NotNull(result.Response);
            Assert.Equal(X25519.KeyBytes, result.Response.ServerEphemeralPublicKey.Length);

            var shared = X25519.DeriveSharedSecret(
                ephemeral.PrivateKey,
                result.Response.ServerEphemeralPublicKey);
            var effective = SessionKeyDerivation.DeriveForwardSecretKey(shared, client.SessionKey);
            var transcript = SessionCanonicalizer.ComputeTranscriptHash(handshake);
            var expected = SessionKeyDerivation.ComputeServerConfirmation(
                effective,
                transcript,
                result.Response.ServerNonce);
            Assert.Equal(expected, result.Response.Hmac);

            var legacy = SessionKeyDerivation.ComputeServerConfirmation(
                client.SessionKey,
                transcript,
                result.Response.ServerNonce);
            Assert.NotEqual(legacy, result.Response.Hmac);
        }
    }
}
