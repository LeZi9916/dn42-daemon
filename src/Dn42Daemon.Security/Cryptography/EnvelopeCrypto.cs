using Dn42Daemon.Contracts.Encoding;
using Dn42Daemon.Contracts.Protocol;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Dn42Daemon.Security.Cryptography
{
    /// <summary>
    /// Direction of an encrypted envelope. The value is used as the four byte nonce prefix.
    /// </summary>
    public enum EnvelopeDirection
    {
        ClientToServer = 0,
        ServerToClient = 1
    }

    /// <summary>
    /// Reason why an envelope operation did not produce a result.
    /// </summary>
    public enum EnvelopeFailureReason
    {
        None = 0,
        InvalidArguments = 1,
        AuthenticationFailed = 2,
        CryptographicFailure = 3
    }

    /// <summary>
    /// Result of an envelope encryption. A failed result never carries diagnostic details that could
    /// leak key material.
    /// </summary>
    public sealed class EnvelopeEncryptionResult
    {
        public bool Success { get; init; }

        public byte[] Ciphertext { get; init; } = [];

        public byte[] Tag { get; init; } = [];

        public EnvelopeFailureReason Failure { get; init; }

        public static EnvelopeEncryptionResult Encrypted(byte[] ciphertext, byte[] tag)
        {
            return new EnvelopeEncryptionResult
            {
                Success = true,
                Ciphertext = ciphertext,
                Tag = tag,
                Failure = EnvelopeFailureReason.None
            };
        }

        public static EnvelopeEncryptionResult Failed(EnvelopeFailureReason reason)
        {
            return new EnvelopeEncryptionResult
            {
                Success = false,
                Failure = reason
            };
        }
    }

    /// <summary>
    /// Result of an envelope decryption. A failed result never carries diagnostic details that could
    /// leak key material or distinguish padding/tag failures.
    /// </summary>
    public sealed class EnvelopeDecryptResult
    {
        public bool Success { get; init; }

        public byte[] Plaintext { get; init; } = [];

        public EnvelopeFailureReason Failure { get; init; }

        public static EnvelopeDecryptResult Decrypted(byte[] plaintext)
        {
            return new EnvelopeDecryptResult
            {
                Success = true,
                Plaintext = plaintext,
                Failure = EnvelopeFailureReason.None
            };
        }

        public static EnvelopeDecryptResult Failed(EnvelopeFailureReason reason)
        {
            return new EnvelopeDecryptResult
            {
                Success = false,
                Failure = reason
            };
        }
    }

    /// <summary>
    /// AES-256-GCM envelope primitives. Nonces are 4-byte direction prefix plus an 8-byte big-endian
    /// counter; the AAD is "v\nsid\nctr\nmethod\npath\nrid" in UTF-8 without a trailing newline.
    /// </summary>
    public static class EnvelopeCrypto
    {
        /// <summary>
        /// AES-GCM nonce size in bytes.
        /// </summary>
        public const int NonceBytes = 12;

        /// <summary>
        /// Builds the 12-byte nonce for a direction and counter.
        /// </summary>
        public static byte[] BuildNonce(EnvelopeDirection direction, long counter)
        {
            if (direction is not (EnvelopeDirection.ClientToServer or EnvelopeDirection.ServerToClient))
            {
                throw new ArgumentOutOfRangeException(nameof(direction), "Unsupported envelope direction.");
            }

            if (counter < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(counter), "Envelope counter must not be negative.");
            }

            var nonce = new byte[NonceBytes];
            BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(0, 4), (uint)direction);
            BinaryPrimitives.WriteInt64BigEndian(nonce.AsSpan(4, 8), counter);
            return nonce;
        }

        /// <summary>
        /// Builds the envelope AAD. The six fields are joined with a single line feed and no trailing
        /// line feed.
        /// </summary>
        public static byte[] BuildAdditionalData(
            int version,
            ReadOnlySpan<byte> sessionId,
            long counter,
            string method,
            string path,
            string requestId)
        {
            ArgumentException.ThrowIfNullOrEmpty(method);
            ArgumentException.ThrowIfNullOrEmpty(path);
            ArgumentException.ThrowIfNullOrEmpty(requestId);

            var text = string.Join(
                "\n",
                version.ToString(CultureInfo.InvariantCulture),
                Base64Url.Encode(sessionId),
                counter.ToString(CultureInfo.InvariantCulture),
                method,
                path,
                requestId);

            return Encoding.UTF8.GetBytes(text);
        }

        /// <summary>
        /// Encrypts a payload for the given direction and counter.
        /// </summary>
        public static EnvelopeEncryptionResult Encrypt(
            ReadOnlySpan<byte> key,
            EnvelopeDirection direction,
            int version,
            long counter,
            ReadOnlySpan<byte> sessionId,
            string method,
            string path,
            string requestId,
            ReadOnlySpan<byte> plaintext)
        {
            if (!ValidateArguments(key, direction, version, counter, method, path, requestId))
            {
                return EnvelopeEncryptionResult.Failed(EnvelopeFailureReason.InvalidArguments);
            }

            try
            {
                using var aes = new AesGcm(key, ProtocolConstants.TagBytes);
                var nonce = BuildNonce(direction, counter);
                var additionalData = BuildAdditionalData(version, sessionId, counter, method, path, requestId);
                var ciphertext = new byte[plaintext.Length];
                var tag = new byte[ProtocolConstants.TagBytes];
                aes.Encrypt(nonce, plaintext, ciphertext, tag, additionalData);
                return EnvelopeEncryptionResult.Encrypted(ciphertext, tag);
            }
            catch (CryptographicException)
            {
                return EnvelopeEncryptionResult.Failed(EnvelopeFailureReason.CryptographicFailure);
            }
            catch (ArgumentException)
            {
                return EnvelopeEncryptionResult.Failed(EnvelopeFailureReason.InvalidArguments);
            }
        }

        /// <summary>
        /// Decrypts and authenticates a payload for the given direction and counter. Authentication
        /// failures are reported without exposing the underlying exception.
        /// </summary>
        public static EnvelopeDecryptResult Decrypt(
            ReadOnlySpan<byte> key,
            EnvelopeDirection direction,
            int version,
            long counter,
            ReadOnlySpan<byte> sessionId,
            string method,
            string path,
            string requestId,
            ReadOnlySpan<byte> ciphertext,
            ReadOnlySpan<byte> tag)
        {
            if (!ValidateArguments(key, direction, version, counter, method, path, requestId) ||
                tag.Length != ProtocolConstants.TagBytes)
            {
                return EnvelopeDecryptResult.Failed(EnvelopeFailureReason.InvalidArguments);
            }

            try
            {
                using var aes = new AesGcm(key, ProtocolConstants.TagBytes);
                var nonce = BuildNonce(direction, counter);
                var additionalData = BuildAdditionalData(version, sessionId, counter, method, path, requestId);
                var plaintext = new byte[ciphertext.Length];
                aes.Decrypt(nonce, ciphertext, tag, plaintext, additionalData);
                return EnvelopeDecryptResult.Decrypted(plaintext);
            }
            catch (CryptographicException)
            {
                return EnvelopeDecryptResult.Failed(EnvelopeFailureReason.AuthenticationFailed);
            }
            catch (ArgumentException)
            {
                return EnvelopeDecryptResult.Failed(EnvelopeFailureReason.InvalidArguments);
            }
        }

        private static bool ValidateArguments(
            ReadOnlySpan<byte> key,
            EnvelopeDirection direction,
            int version,
            long counter,
            string method,
            string path,
            string requestId)
        {
            if (key.Length != ProtocolConstants.SessionKeyBytes)
            {
                return false;
            }

            if (direction is not (EnvelopeDirection.ClientToServer or EnvelopeDirection.ServerToClient))
            {
                return false;
            }

            if (version <= 0 || counter < 0)
            {
                return false;
            }

            if (!IsSafeLineValue(method) || !IsSafeLineValue(path) || !IsSafeLineValue(requestId))
            {
                return false;
            }

            return true;
        }

        private static bool IsSafeLineValue(string value)
        {
            return !string.IsNullOrEmpty(value) &&
                !value.Contains('\r', StringComparison.Ordinal) &&
                !value.Contains('\n', StringComparison.Ordinal);
        }
    }
}
