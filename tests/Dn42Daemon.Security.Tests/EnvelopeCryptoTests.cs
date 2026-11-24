using Dn42Daemon.Contracts.Encoding;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Cryptography;
using Dn42Daemon.Security.Tests.TestSupport;
using System.Text;
using Xunit;

namespace Dn42Daemon.Security.Tests
{
    public sealed class EnvelopeCryptoTests
    {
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

        private sealed class EnvelopeFixture
        {
            public required byte[] Key { get; init; }

            public required byte[] SessionId { get; init; }

            public required byte[] Ciphertext { get; init; }

            public required byte[] Tag { get; init; }
        }
    }
}
