using Dn42Daemon.Security.Protocol;
using Dn42Daemon.Security.Tests.TestSupport;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    /// <summary>
    /// Contains unit tests for session key derivation.
    /// </summary>
    public sealed class SessionKeyDerivationTests
    {
        /// <summary>
        /// Transcript hash is sha256 of handshake.
        /// </summary>
        [Fact]
        public void TranscriptHashIsSha256OfHandshake()
        {
            var handshake = TestData.Utf8("dn42-daemon-session-v1\nabc\n");

            Assert.Equal(SHA256.HashData(handshake), SessionCanonicalizer.ComputeTranscriptHash(handshake));
        }

        /// <summary>
        /// Derived keys match independent hkdf.
        /// </summary>
        [Fact]
        public void DerivedKeysMatchIndependentHkdf()
        {
            var sessionKey = TestData.SessionKey();
            var transcriptHash = TestData.Sha256(TestData.Utf8("transcript"));

            var requestKey = SessionKeyDerivation.DeriveRequestKey(sessionKey, transcriptHash);
            var responseKey = SessionKeyDerivation.DeriveResponseKey(sessionKey, transcriptHash);

            var expectedRequest = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                sessionKey,
                32,
                transcriptHash,
                Encoding.UTF8.GetBytes("dn42-daemon/v1/c2s"));

            var expectedResponse = HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                sessionKey,
                32,
                transcriptHash,
                Encoding.UTF8.GetBytes("dn42-daemon/v1/s2c"));

            Assert.Equal(expectedRequest, requestKey);
            Assert.Equal(expectedResponse, responseKey);
            Assert.Equal(32, requestKey.Length);
            Assert.Equal(32, responseKey.Length);
            Assert.NotEqual(requestKey, responseKey);
        }

        /// <summary>
        /// Server confirmation matches independent hmac.
        /// </summary>
        [Fact]
        public void ServerConfirmationMatchesIndependentHmac()
        {
            var sessionKey = TestData.SessionKey();
            var transcriptHash = TestData.Sha256(TestData.Utf8("transcript"));
            var serverNonce = TestData.Nonce(0x80);

            var confirmation = SessionKeyDerivation.ComputeServerConfirmation(
                sessionKey,
                transcriptHash,
                serverNonce);

            var data = Encoding.UTF8.GetBytes(
                "server-confirm\n" +
                Dn42Daemon.Contracts.Encoding.Base64Url.Encode(transcriptHash) +
                "\n" +
                Dn42Daemon.Contracts.Encoding.Base64Url.Encode(serverNonce));

            Assert.Equal(HMACSHA256.HashData(sessionKey, data), confirmation);
        }

        /// <summary>
        /// Server confirmation binds transcript and nonce.
        /// </summary>
        [Fact]
        public void ServerConfirmationBindsTranscriptAndNonce()
        {
            var sessionKey = TestData.SessionKey();
            var transcriptHash = TestData.Sha256(TestData.Utf8("transcript"));

            var first = SessionKeyDerivation.ComputeServerConfirmation(
                sessionKey,
                transcriptHash,
                TestData.Nonce(0x01));

            var second = SessionKeyDerivation.ComputeServerConfirmation(
                sessionKey,
                transcriptHash,
                TestData.Nonce(0x02));

            var third = SessionKeyDerivation.ComputeServerConfirmation(
                sessionKey,
                TestData.Sha256(TestData.Utf8("other")),
                TestData.Nonce(0x01));

            Assert.NotEqual(first, second);
            Assert.NotEqual(first, third);
        }
    }
}
