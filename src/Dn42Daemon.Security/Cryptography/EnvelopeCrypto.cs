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
        /// <summary>Envelope traffic sent from the client to the server.</summary>
        ClientToServer = 0,
        /// <summary>Envelope traffic sent from the server to the client.</summary>
        ServerToClient = 1
    }

    /// <summary>
    /// Reason why an envelope operation did not produce a result.
    /// </summary>
    public enum EnvelopeFailureReason
    {
        /// <summary>No failure occurred.</summary>
        None = 0,
        /// <summary>One or more operation arguments were invalid.</summary>
        InvalidArguments = 1,
        /// <summary>The authentication tag did not match the ciphertext and additional data.</summary>
        AuthenticationFailed = 2,
        /// <summary>The cryptographic provider rejected the operation.</summary>
        CryptographicFailure = 3
    }

    /// <summary>
    /// Result of an envelope encryption. A failed result never carries diagnostic details that could
    /// leak key material.
    /// </summary>
    public sealed class EnvelopeEncryptionResult
    {
        /// <summary>Gets a value indicating whether encryption succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>Gets the encrypted payload bytes.</summary>
        public byte[] Ciphertext { get; init; } = [];

        /// <summary>Gets the AES-GCM authentication tag.</summary>
        public byte[] Tag { get; init; } = [];

        /// <summary>Gets the reason encryption failed.</summary>
        public EnvelopeFailureReason Failure { get; init; }

        /// <summary>Creates a successful encryption result.</summary>
        /// <param name="ciphertext">The encrypted payload bytes.</param>
        /// <param name="tag">The authentication tag for the payload.</param>
        /// <returns>A successful encryption result carrying the ciphertext and tag.</returns>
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

        /// <summary>Creates a failed encryption result.</summary>
        /// <param name="reason">The reason the operation failed.</param>
        /// <returns>A failed encryption result with no ciphertext or tag.</returns>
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
        /// <summary>Gets a value indicating whether decryption succeeded.</summary>
        public bool Success { get; init; }

        /// <summary>Gets the authenticated plaintext bytes.</summary>
        public byte[] Plaintext { get; init; } = [];

        /// <summary>Gets the reason decryption failed.</summary>
        public EnvelopeFailureReason Failure { get; init; }

        /// <summary>Creates a successful decryption result.</summary>
        /// <param name="plaintext">The authenticated plaintext bytes.</param>
        /// <returns>A successful decryption result carrying the plaintext.</returns>
        public static EnvelopeDecryptResult Decrypted(byte[] plaintext)
        {
            return new EnvelopeDecryptResult
            {
                Success = true,
                Plaintext = plaintext,
                Failure = EnvelopeFailureReason.None
            };
        }

        /// <summary>Creates a failed decryption result.</summary>
        /// <param name="reason">The reason the operation failed.</param>
        /// <returns>A failed decryption result with no plaintext.</returns>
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
        /// <param name="direction">The direction prefix to place in the nonce.</param>
        /// <param name="counter">The big-endian counter to place in the nonce.</param>
        /// <returns>The 12-byte AES-GCM nonce.</returns>
        /// <exception cref="ArgumentOutOfRangeException">The direction is unsupported or the counter is negative.</exception>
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
        /// <param name="version">The protocol version.</param>
        /// <param name="sessionId">The session identifier to encode.</param>
        /// <param name="counter">The envelope counter.</param>
        /// <param name="method">The HTTP method bound into the AAD.</param>
        /// <param name="path">The request path bound into the AAD.</param>
        /// <param name="requestId">The request identifier bound into the AAD.</param>
        /// <returns>The UTF-8 encoded additional authenticated data.</returns>
        /// <exception cref="ArgumentException">A text field is empty or contains an invalid line value.</exception>
        /// <exception cref="ArgumentNullException">A required text field is <see langword="null"/>.</exception>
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
        /// <param name="key">The 32-byte session key.</param>
        /// <param name="direction">The direction of the encrypted traffic.</param>
        /// <param name="version">The protocol version.</param>
        /// <param name="counter">The strict envelope counter.</param>
        /// <param name="sessionId">The session identifier bound into the AAD.</param>
        /// <param name="method">The HTTP method bound into the AAD.</param>
        /// <param name="path">The request path bound into the AAD.</param>
        /// <param name="requestId">The request identifier bound into the AAD.</param>
        /// <param name="plaintext">The payload to encrypt.</param>
        /// <returns>A result containing the ciphertext and tag, or a failure reason.</returns>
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
        /// <param name="key">The 32-byte session key.</param>
        /// <param name="direction">The direction of the encrypted traffic.</param>
        /// <param name="version">The protocol version.</param>
        /// <param name="counter">The strict envelope counter.</param>
        /// <param name="sessionId">The session identifier bound into the AAD.</param>
        /// <param name="method">The HTTP method bound into the AAD.</param>
        /// <param name="path">The request path bound into the AAD.</param>
        /// <param name="requestId">The request identifier bound into the AAD.</param>
        /// <param name="ciphertext">The encrypted payload.</param>
        /// <param name="tag">The authentication tag for the payload.</param>
        /// <returns>A result containing the authenticated plaintext, or a failure reason.</returns>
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

        /// <param name="key">The session key to validate.</param>
        /// <param name="direction">The envelope direction to validate.</param>
        /// <param name="version">The protocol version to validate.</param>
        /// <param name="counter">The envelope counter to validate.</param>
        /// <param name="method">The HTTP method to validate.</param>
        /// <param name="path">The request path to validate.</param>
        /// <param name="requestId">The request identifier to validate.</param>
        /// <returns><see langword="true"/> when all arguments are safe to use; otherwise, <see langword="false"/>.</returns>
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

        /// <param name="value">The text to validate.</param>
        /// <returns><see langword="true"/> when the value is non-empty and contains no line breaks.</returns>
        private static bool IsSafeLineValue(string value)
        {
            return !string.IsNullOrEmpty(value) &&
                !value.Contains('\r', StringComparison.Ordinal) &&
                !value.Contains('\n', StringComparison.Ordinal);
        }
    }
}
