using Dn42Daemon.Contracts.Encoding;
using Dn42Daemon.Contracts.Protocol;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Dn42Daemon.Security.Protocol
{
    /// <summary>
    /// Builds the canonical byte representations that are signed and hashed by the session handshake.
    /// All values are UTF-8 encoded and separated by a single line feed; the handshake and response
    /// strings terminate with a line feed after their last field.
    /// </summary>
    public static class SessionCanonicalizer
    {
        /// <summary>
        /// Maps an <see cref="AuthenticationMethod"/> to the wire name used in the canonical handshake.
        /// </summary>
        /// <param name="method">The authentication method to map.</param>
        /// <returns>The canonical wire name for the method.</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="method"/> is not supported.</exception>
        public static string GetAuthenticationMethodName(AuthenticationMethod method)
        {
            return method switch
            {
                AuthenticationMethod.OpenPgp => "openpgp",
                AuthenticationMethod.Ssh => "ssh",
                _ => throw new ArgumentOutOfRangeException(nameof(method), "Unsupported authentication method.")
            };
        }

        /// <summary>
        /// Builds the canonical handshake bytes signed by the client.
        /// </summary>
        /// <param name="request">The session request to serialize.</param>
        /// <param name="nodeName">The node name bound into the handshake.</param>
        /// <returns>The UTF-8 encoded canonical handshake bytes.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentException">A required text value is empty, or the authentication method is unsupported.</exception>
        public static byte[] BuildHandshakeBytes(SessionRequest request, string nodeName)
        {
            ArgumentNullException.ThrowIfNull(request);
            ArgumentException.ThrowIfNullOrEmpty(nodeName);
            ArgumentException.ThrowIfNullOrEmpty(request.ClientIdentity);

            var lines = new List<string>(9)
            {
                ProtocolConstants.HandshakePrefix,
                Base64Url.Encode(request.SessionId),
                Base64Url.Encode(request.ClientNonce),
                FormatUnixSeconds(request.IssuedAt),
                FormatUnixSeconds(request.ExpiresAt),
                GetAuthenticationMethodName(request.AuthMethod),
                request.ClientIdentity,
                nodeName,
                Base64Url.Encode(ComputeEncryptedSessionKeyDigest(request.EncryptedSessionKey)),
                Base64Url.Encode(request.ClientEphemeralPublicKey)
            };

            return JoinLines(lines);
        }

        /// <summary>
        /// Builds the canonical response bytes for an already assembled response.
        /// The transcript hash is not carried in the response model; the client recomputes it from the
        /// handshake it signed.
        /// </summary>
        /// <param name="response">The session response to serialize.</param>
        /// <param name="transcriptHash">The handshake transcript hash to include.</param>
        /// <returns>The UTF-8 encoded canonical response bytes.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="response"/> is <see langword="null"/>.</exception>
        public static byte[] BuildResponseBytes(SessionResponse response, ReadOnlySpan<byte> transcriptHash)
        {
            ArgumentNullException.ThrowIfNull(response);

            var lines = new List<string>(5)
            {
                ProtocolConstants.ResponsePrefix,
                Base64Url.Encode(response.SessionId),
                Base64Url.Encode(response.ServerNonce),
                Base64Url.Encode(response.Hmac),
                Base64Url.Encode(transcriptHash),
                Base64Url.Encode(response.ServerEphemeralPublicKey)
            };

            return JoinLines(lines);
        }

        /// <summary>
        /// Computes SHA-256 over the encrypted session key as it appears in the handshake.
        /// </summary>
        /// <param name="encryptedSessionKey">The encrypted session key bytes from the handshake.</param>
        /// <returns>The SHA-256 digest of the encrypted session key.</returns>
        public static byte[] ComputeEncryptedSessionKeyDigest(ReadOnlySpan<byte> encryptedSessionKey)
        {
            return SHA256.HashData(encryptedSessionKey);
        }

        /// <summary>
        /// Computes the transcript hash over the canonical handshake bytes.
        /// </summary>
        /// <param name="handshakeBytes">The canonical handshake bytes.</param>
        /// <returns>The SHA-256 transcript hash.</returns>
        public static byte[] ComputeTranscriptHash(ReadOnlySpan<byte> handshakeBytes)
        {
            return SHA256.HashData(handshakeBytes);
        }

        /// <summary>
        /// Builds the server confirmation input:
        /// "server-confirm\n" + base64url(transcriptHash) + "\n" + base64url(serverNonce).
        /// </summary>
        /// <param name="transcriptHash">The handshake transcript hash to include.</param>
        /// <param name="serverNonce">The server nonce to include.</param>
        /// <returns>The UTF-8 encoded server confirmation input.</returns>
        public static byte[] BuildServerConfirmationBytes(ReadOnlySpan<byte> transcriptHash, ReadOnlySpan<byte> serverNonce)
        {
            var text = string.Concat(
                ProtocolConstants.ServerConfirmPrefix,
                "\n",
                Base64Url.Encode(transcriptHash),
                "\n",
                Base64Url.Encode(serverNonce));

            return Encoding.UTF8.GetBytes(text);
        }

        /// <summary>
        /// Formats a Unix timestamp using the invariant culture.
        /// </summary>
        /// <param name="value">The Unix timestamp to format.</param>
        /// <returns>The invariant-culture decimal representation of the timestamp.</returns>
        public static string FormatUnixSeconds(long value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        /// <param name="lines">The canonical field values to join.</param>
        /// <returns>The UTF-8 encoded lines, each terminated by a line feed.</returns>
        private static byte[] JoinLines(IReadOnlyList<string> lines)
        {
            var builder = new StringBuilder();
            foreach (var line in lines)
            {
                builder.Append(line);
                builder.Append('\n');
            }

            return Encoding.UTF8.GetBytes(builder.ToString());
        }
    }
}
