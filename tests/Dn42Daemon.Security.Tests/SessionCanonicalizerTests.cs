using Dn42Daemon.Contracts.Encoding;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Protocol;
using Dn42Daemon.Security.Tests.TestSupport;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    /// <summary>
    /// Contains unit tests for session canonicalizer.
    /// </summary>
    public sealed class SessionCanonicalizerTests
    {
        /// <summary>
        /// Build handshake bytes matches canonical layout.
        /// </summary>
        [Fact]
        public void BuildHandshakeBytesMatchesCanonicalLayout()
        {
            var sessionId = Enumerable.Range(0, 16).Select(index => (byte)index).ToArray();
            var clientNonce = Enumerable.Range(0, 32).Select(index => (byte)index).ToArray();
            var encryptedSessionKey = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
            var ephemeralPublicKey = Enumerable.Repeat((byte)0x42, 32).ToArray();

            var request = new SessionRequest
            {
                V = ProtocolConstants.Version,
                AuthMethod = AuthenticationMethod.OpenPgp,
                ClientIdentity = "alice@example.dn42",
                SessionId = sessionId,
                ClientNonce = clientNonce,
                IssuedAt = 1_700_000_000,
                ExpiresAt = 1_700_000_100,
                EncryptedSessionKey = encryptedSessionKey,
                ClientEphemeralPublicKey = ephemeralPublicKey,
                Signature = [0x01]
            };

            var expected = string.Concat(
                "dn42-daemon-session-v1\n",
                Base64Url.Encode(sessionId),
                "\n",
                Base64Url.Encode(clientNonce),
                "\n",
                "1700000000\n",
                "1700000100\n",
                "openpgp\n",
                "alice@example.dn42\n",
                "cn1\n",
                Base64Url.Encode(SHA256.HashData(encryptedSessionKey)),
                "\n",
                Base64Url.Encode(ephemeralPublicKey),
                "\n");

            var actual = Encoding.UTF8.GetString(SessionCanonicalizer.BuildHandshakeBytes(request, "cn1"));

            Assert.Equal(expected, actual);
            Assert.DoesNotContain("\r", actual, StringComparison.Ordinal);
            Assert.EndsWith("\n", actual, StringComparison.Ordinal);
            Assert.Equal(10, actual.Split('\n').Length - 1);
        }

        /// <summary>
        /// Build handshake bytes uses ssh wire name.
        /// </summary>
        [Fact]
        public void BuildHandshakeBytesUsesSshWireName()
        {
            var handshake = SessionCanonicalizer.BuildHandshakeBytes(
                new SessionRequest
                {
                    V = ProtocolConstants.Version,
                    AuthMethod = AuthenticationMethod.Ssh,
                    ClientIdentity = "bob",
                    SessionId = TestData.SessionId(),
                    ClientNonce = TestData.Nonce(),
                    IssuedAt = 10,
                    ExpiresAt = 20,
                    EncryptedSessionKey = [0x01],
                    ClientEphemeralPublicKey = Enumerable.Repeat((byte)0x42, 32).ToArray(),
                    Signature = [0x02]
                },
                "cn2");

            var text = Encoding.UTF8.GetString(handshake);
            Assert.Contains("\nssh\nbob\ncn2\n", text, StringComparison.Ordinal);
        }

        /// <summary>
        /// Build response bytes matches canonical layout.
        /// </summary>
        [Fact]
        public void BuildResponseBytesMatchesCanonicalLayout()
        {
            var sessionId = Enumerable.Range(0, 16).Select(index => (byte)index).ToArray();
            var serverNonce = Enumerable.Repeat((byte)0xAB, 32).ToArray();
            var hmac = Enumerable.Repeat((byte)0xCD, 32).ToArray();
            var transcriptHash = Enumerable.Range(0, 32).Select(index => (byte)index).ToArray();
            var serverEphemeralPublicKey = Enumerable.Repeat((byte)0x43, 32).ToArray();

            var response = new SessionResponse
            {
                V = ProtocolConstants.Version,
                SessionId = sessionId,
                ServerNonce = serverNonce,
                ServerEphemeralPublicKey = serverEphemeralPublicKey,
                ServerIdentity = "cn1",
                IssuedAt = 1_700_000_000,
                ExpiresAt = 1_700_028_800,
                Hmac = hmac
            };

            var expected = string.Concat(
                "dn42-daemon-session-response-v1\n",
                Base64Url.Encode(sessionId),
                "\n",
                Base64Url.Encode(serverNonce),
                "\n",
                Base64Url.Encode(hmac),
                "\n",
                Base64Url.Encode(transcriptHash),
                "\n",
                Base64Url.Encode(serverEphemeralPublicKey),
                "\n");

            var actual = Encoding.UTF8.GetString(
                SessionCanonicalizer.BuildResponseBytes(response, transcriptHash));

            Assert.Equal(expected, actual);
            Assert.DoesNotContain("\r", actual, StringComparison.Ordinal);
        }

        /// <summary>
        /// Server confirmation bytes have no trailing line feed.
        /// </summary>
        [Fact]
        public void ServerConfirmationBytesHaveNoTrailingLineFeed()
        {
            var transcriptHash = TestData.Sha256([1, 2, 3]);
            var serverNonce = TestData.Nonce();

            var expected = "server-confirm\n" +
                Base64Url.Encode(transcriptHash) +
                "\n" +
                Base64Url.Encode(serverNonce);

            var actual = Encoding.UTF8.GetString(
                SessionCanonicalizer.BuildServerConfirmationBytes(transcriptHash, serverNonce));

            Assert.Equal(expected, actual);
            Assert.DoesNotContain("\n", actual[^1..], StringComparison.Ordinal);
        }

        /// <summary>
        /// Authentication method names match wire format.
        /// </summary>
        /// <param name="method">The method.</param>
        /// <param name="expected">The expected.</param>
        [Theory]
        [InlineData(AuthenticationMethod.OpenPgp, "openpgp")]
        [InlineData(AuthenticationMethod.Ssh, "ssh")]
        public void AuthenticationMethodNamesMatchWireFormat(AuthenticationMethod method, string expected)
        {
            Assert.Equal(expected, SessionCanonicalizer.GetAuthenticationMethodName(method));
        }

        /// <summary>
        /// Format unix seconds uses invariant decimal.
        /// </summary>
        [Fact]
        public void FormatUnixSecondsUsesInvariantDecimal()
        {
            Assert.Equal("1700000000", SessionCanonicalizer.FormatUnixSeconds(1_700_000_000));
            Assert.Equal("0", SessionCanonicalizer.FormatUnixSeconds(0));
            Assert.Equal("-1", SessionCanonicalizer.FormatUnixSeconds(-1));
        }

        /// <summary>
        /// Build handshake rejects undefined auth method.
        /// </summary>
        [Fact]
        public void BuildHandshakeRejectsUndefinedAuthMethod()
        {
            var request = new SessionRequest
            {
                V = ProtocolConstants.Version,
                AuthMethod = (AuthenticationMethod)99,
                ClientIdentity = "alice",
                SessionId = TestData.SessionId(),
                ClientNonce = TestData.Nonce(),
                IssuedAt = 1,
                ExpiresAt = 2
            };

            Assert.Throws<ArgumentOutOfRangeException>(
                () => SessionCanonicalizer.BuildHandshakeBytes(request, "cn1"));
        }
    }
}
