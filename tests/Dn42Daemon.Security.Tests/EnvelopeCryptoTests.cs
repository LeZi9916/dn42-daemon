using Dn42Daemon.Contracts.Encoding;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Tests.TestSupport;
using System.Text;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    /// <summary>
    /// Contains unit tests for envelope crypto.
    /// </summary>
    public sealed class EnvelopeCryptoTests
    {
        /// <summary>
        /// Nonce uses direction prefix and big endian counter.
        /// </summary>
        [Fact]
        public void NonceUsesDirectionPrefixAndBigEndianCounter()
        {
            var clientNonce = EnvelopeCrypto.BuildNonce(EnvelopeDirection.ClientToServer, 0x0102030405060708);
            var serverNonce = EnvelopeCrypto.BuildNonce(EnvelopeDirection.ServerToClient, 0x0102030405060708);

            Assert.Equal(
                new byte[] { 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8 },
                clientNonce);

            Assert.Equal(
                new byte[] { 0, 0, 0, 1, 1, 2, 3, 4, 5, 6, 7, 8 },
                serverNonce);

            Assert.Equal(EnvelopeCrypto.NonceBytes, clientNonce.Length);
        }

        /// <summary>
        /// Additional data matches canonical layout.
        /// </summary>
        [Fact]
        public void AdditionalDataMatchesCanonicalLayout()
        {
            var sessionId = TestData.SessionId();

            var aad = EnvelopeCrypto.BuildAdditionalData(1, sessionId, 5, "POST", "/v1/state", "req-1");

            var expected = "1\n" +
                Base64Url.Encode(sessionId) +
                "\n5\nPOST\n/v1/state\nreq-1";

            Assert.Equal(expected, Encoding.UTF8.GetString(aad));
            Assert.DoesNotContain("\n", Encoding.UTF8.GetString(aad[^1..]), StringComparison.Ordinal);
        }

        /// <summary>
        /// Encrypt decrypt round trips.
        /// </summary>
        [Fact]
        public void EncryptDecryptRoundTrips()
        {
            var key = TestData.SessionKey();
            var sessionId = TestData.SessionId();
            var plaintext = Encoding.UTF8.GetBytes("{\"command\":\"state\"}");

            var encrypted = EnvelopeCrypto.Encrypt(
                key,
                EnvelopeDirection.ClientToServer,
                ProtocolConstants.Version,
                7,
                sessionId,
                "POST",
                "/v1/state",
                "req-7",
                plaintext);

            Assert.True(encrypted.Success, encrypted.Failure.ToString());
            Assert.Equal(plaintext.Length, encrypted.Ciphertext.Length);
            Assert.Equal(ProtocolConstants.TagBytes, encrypted.Tag.Length);

            var decrypted = DecryptTest(
                key,
                EnvelopeDirection.ClientToServer,
                7,
                sessionId,
                "POST",
                "/v1/state",
                "req-7",
                encrypted.Ciphertext,
                encrypted.Tag);

            Assert.True(decrypted.Success, decrypted.Failure.ToString());
            Assert.Equal(plaintext, decrypted.Plaintext);
        }

        /// <summary>
        /// Empty plaintext round trips.
        /// </summary>
        [Fact]
        public void EmptyPlaintextRoundTrips()
        {
            var key = TestData.SessionKey();

            var encrypted = EnvelopeCrypto.Encrypt(
                key,
                EnvelopeDirection.ServerToClient,
                ProtocolConstants.Version,
                0,
                TestData.SessionId(),
                "GET",
                "/v1/health",
                "req-0",
                []);

            Assert.True(encrypted.Success);
            Assert.Empty(encrypted.Ciphertext);

            var decrypted = DecryptTest(
                key,
                EnvelopeDirection.ServerToClient,
                0,
                TestData.SessionId(),
                "GET",
                "/v1/health",
                "req-0",
                encrypted.Ciphertext,
                encrypted.Tag);

            Assert.True(decrypted.Success);
            Assert.Empty(decrypted.Plaintext);
        }

        /// <summary>
        /// Decrypt rejects tampered ciphertext.
        /// </summary>
        [Fact]
        public void DecryptRejectsTamperedCiphertext()
        {
            var fixture = CreateFixture();
            var tampered = (byte[])fixture.Ciphertext.Clone();
            tampered[0] ^= 0xFF;

            var result = DecryptTest(
                fixture.Key,
                EnvelopeDirection.ClientToServer,
                1,
                fixture.SessionId,
                "POST",
                "/v1/state",
                "req-1",
                tampered,
                fixture.Tag);

            Assert.False(result.Success);
            Assert.Equal(EnvelopeFailureReason.AuthenticationFailed, result.Failure);
            Assert.Empty(result.Plaintext);
        }

        /// <summary>
        /// Decrypt rejects tampered tag.
        /// </summary>
        [Fact]
        public void DecryptRejectsTamperedTag()
        {
            var fixture = CreateFixture();
            var tampered = (byte[])fixture.Tag.Clone();
            tampered[0] ^= 0xFF;

            var result = DecryptTest(
                fixture.Key,
                EnvelopeDirection.ClientToServer,
                1,
                fixture.SessionId,
                "POST",
                "/v1/state",
                "req-1",
                fixture.Ciphertext,
                tampered);

            Assert.False(result.Success);
            Assert.Equal(EnvelopeFailureReason.AuthenticationFailed, result.Failure);
        }

        /// <summary>
        /// Decrypt rejects wrong direction counter and context.
        /// </summary>
        [Fact]
        public void DecryptRejectsWrongDirectionCounterAndContext()
        {
            var fixture = CreateFixture();

            Assert.False(DecryptTest(
                fixture.Key,
                EnvelopeDirection.ServerToClient,
                1,
                fixture.SessionId,
                "POST",
                "/v1/state",
                "req-1",
                fixture.Ciphertext,
                fixture.Tag).Success);

            Assert.False(DecryptTest(
                fixture.Key,
                EnvelopeDirection.ClientToServer,
                2,
                fixture.SessionId,
                "POST",
                "/v1/state",
                "req-1",
                fixture.Ciphertext,
                fixture.Tag).Success);

            Assert.False(DecryptTest(
                fixture.Key,
                EnvelopeDirection.ClientToServer,
                1,
                TestData.SessionId(0x70),
                "POST",
                "/v1/state",
                "req-1",
                fixture.Ciphertext,
                fixture.Tag).Success);

            Assert.False(DecryptTest(
                fixture.Key,
                EnvelopeDirection.ClientToServer,
                1,
                fixture.SessionId,
                "PUT",
                "/v1/state",
                "req-1",
                fixture.Ciphertext,
                fixture.Tag).Success);

            Assert.False(DecryptTest(
                fixture.Key,
                EnvelopeDirection.ClientToServer,
                1,
                fixture.SessionId,
                "POST",
                "/v1/other",
                "req-1",
                fixture.Ciphertext,
                fixture.Tag).Success);

            Assert.False(DecryptTest(
                fixture.Key,
                EnvelopeDirection.ClientToServer,
                1,
                fixture.SessionId,
                "POST",
                "/v1/state",
                "req-2",
                fixture.Ciphertext,
                fixture.Tag).Success);

            Assert.False(DecryptTest(
                TestData.SessionKey(0x90),
                EnvelopeDirection.ClientToServer,
                1,
                fixture.SessionId,
                "POST",
                "/v1/state",
                "req-1",
                fixture.Ciphertext,
                fixture.Tag).Success);
        }

        /// <summary>
        /// Decrypt rejects invalid arguments without details.
        /// </summary>
        [Fact]
        public void DecryptRejectsInvalidArgumentsWithoutDetails()
        {
            var key = TestData.SessionKey();

            Assert.Equal(
                EnvelopeFailureReason.InvalidArguments,
                DecryptTest(
                    key,
                    EnvelopeDirection.ClientToServer,
                    1,
                    TestData.SessionId(),
                    "POST",
                    "/v1/state",
                    "req-1",
                    [1, 2, 3],
                    [1, 2]).Failure);

            Assert.Equal(
                EnvelopeFailureReason.InvalidArguments,
                EnvelopeCrypto.Encrypt(
                    [1, 2, 3],
                    EnvelopeDirection.ClientToServer,
                    1,
                    0,
                    TestData.SessionId(),
                    "POST",
                    "/v1/state",
                    "req-1",
                    [1]).Failure);
        }

        /// <summary>
        /// Decrypt result does not expose exception text.
        /// </summary>
        [Fact]
        public void DecryptResultDoesNotExposeExceptionText()
        {
            var fixture = CreateFixture();
            var tampered = (byte[])fixture.Tag.Clone();
            tampered[^1] ^= 0x01;

            var result = DecryptTest(
                fixture.Key,
                EnvelopeDirection.ClientToServer,
                1,
                fixture.SessionId,
                "POST",
                "/v1/state",
                "req-1",
                fixture.Ciphertext,
                tampered);

            Assert.False(result.Success);
            Assert.Empty(result.Plaintext);
            Assert.Equal(EnvelopeFailureReason.AuthenticationFailed, result.Failure);
        }

        /// <summary>
        /// Performs decrypt test.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="direction">The direction.</param>
        /// <param name="counter">The counter.</param>
        /// <param name="sessionId">The session id.</param>
        /// <param name="method">The method.</param>
        /// <param name="path">The path.</param>
        /// <param name="requestId">The request id.</param>
        /// <param name="ciphertext">The ciphertext.</param>
        /// <param name="tag">The tag.</param>
        /// <returns>The computed result.</returns>
        private static EnvelopeDecryptResult DecryptTest(
            byte[] key,
            EnvelopeDirection direction,
            long counter,
            byte[] sessionId,
            string method,
            string path,
            string requestId,
            byte[] ciphertext,
            byte[] tag)
        {
            return EnvelopeCrypto.Decrypt(
                key,
                direction,
                ProtocolConstants.Version,
                counter,
                sessionId,
                method,
                path,
                requestId,
                ciphertext,
                tag);
        }

        /// <summary>
        /// Creates fixture.
        /// </summary>
        /// <returns>The computed result.</returns>
        private static EnvelopeFixture CreateFixture()
        {
            var key = TestData.SessionKey();
            var sessionId = TestData.SessionId();

            var encrypted = EnvelopeCrypto.Encrypt(
                key,
                EnvelopeDirection.ClientToServer,
                1,
                1,
                sessionId,
                "POST",
                "/v1/state",
                "req-1",
                Encoding.UTF8.GetBytes("payload"));

            Assert.True(encrypted.Success);

            return new EnvelopeFixture
            {
                Key = key,
                SessionId = sessionId,
                Ciphertext = encrypted.Ciphertext,
                Tag = encrypted.Tag
            };
        }

        /// <summary>
        /// Provides the envelope fixture implementation used by tests.
        /// </summary>
        private sealed class EnvelopeFixture
        {
            /// <summary>
            /// Gets or sets the key.
            /// </summary>
            public required byte[] Key { get; init; }

            /// <summary>
            /// Gets or sets the session id.
            /// </summary>
            public required byte[] SessionId { get; init; }

            /// <summary>
            /// Gets or sets the ciphertext.
            /// </summary>
            public required byte[] Ciphertext { get; init; }

            /// <summary>
            /// Gets or sets the tag.
            /// </summary>
            public required byte[] Tag { get; init; }
        }
    }
}
