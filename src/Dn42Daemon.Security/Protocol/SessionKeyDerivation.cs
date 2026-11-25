using Dn42Daemon.Contracts.Protocol;
using System.Security.Cryptography;
using System.Text;

namespace Dn42Daemon.Security.Protocol
{
    /// <summary>
    /// Derives the directional session keys and the server confirmation value from the negotiated
    /// session key and transcript hash.
    /// </summary>
    public static class SessionKeyDerivation
    {
        /// <summary>
        /// Number of bytes in each derived directional key.
        /// </summary>
        public const int KeyBytes = ProtocolConstants.SessionKeyBytes;

        /// <summary>The HKDF info label for client-to-server session keys.</summary>
        private static readonly byte[] s_requestInfo = Encoding.UTF8.GetBytes(ProtocolConstants.C2sInfo);
        /// <summary>The HKDF info label for server-to-client session keys.</summary>
        private static readonly byte[] s_responseInfo = Encoding.UTF8.GetBytes(ProtocolConstants.S2cInfo);
        /// <summary>The HKDF info label for combining long-term and ephemeral secrets.</summary>
        private static readonly byte[] s_ephemeralInfo = Encoding.UTF8.GetBytes("dn42-daemon/v1/x25519");

        /// <summary>
        /// Combines the PGP-protected payload secret with the ephemeral X25519 shared secret. The
        /// ephemeral secret is not persisted, so a later compromise of the long-term node key cannot
        /// recover the resulting session secret.
        /// </summary>
        /// <param name="ephemeralSharedSecret">The X25519 shared secret used as HKDF input key material.</param>
        /// <param name="payloadSessionKey">The long-term protected session key used as HKDF salt.</param>
        /// <returns>The derived forward-secret session key.</returns>
        public static byte[] DeriveForwardSecretKey(
            ReadOnlySpan<byte> ephemeralSharedSecret,
            ReadOnlySpan<byte> payloadSessionKey)
        {
            var key = new byte[KeyBytes];
            HKDF.DeriveKey(
                HashAlgorithmName.SHA256,
                payloadSessionKey,
                key,
                ephemeralSharedSecret,
                s_ephemeralInfo);
            return key;
        }

        /// <summary>
        /// HKDF-SHA256(sessionKey, salt = transcriptHash, info = "dn42-daemon/v1/c2s", 32 bytes).
        /// </summary>
        /// <param name="sessionKey">The negotiated session key.</param>
        /// <param name="transcriptHash">The handshake transcript hash used as HKDF salt.</param>
        /// <returns>The client-to-server session key.</returns>
        public static byte[] DeriveRequestKey(ReadOnlySpan<byte> sessionKey, ReadOnlySpan<byte> transcriptHash)
        {
            var key = new byte[KeyBytes];
            HKDF.DeriveKey(HashAlgorithmName.SHA256, sessionKey, key, transcriptHash, s_requestInfo);
            return key;
        }

        /// <summary>
        /// HKDF-SHA256(sessionKey, salt = transcriptHash, info = "dn42-daemon/v1/s2c", 32 bytes).
        /// </summary>
        /// <param name="sessionKey">The negotiated session key.</param>
        /// <param name="transcriptHash">The handshake transcript hash used as HKDF salt.</param>
        /// <returns>The server-to-client session key.</returns>
        public static byte[] DeriveResponseKey(ReadOnlySpan<byte> sessionKey, ReadOnlySpan<byte> transcriptHash)
        {
            var key = new byte[KeyBytes];
            HKDF.DeriveKey(HashAlgorithmName.SHA256, sessionKey, key, transcriptHash, s_responseInfo);
            return key;
        }

        /// <summary>
        /// HMAC-SHA256(sessionKey, "server-confirm\n" + base64url(transcriptHash) + "\n" + base64url(serverNonce)).
        /// </summary>
        /// <param name="sessionKey">The negotiated session key used as the HMAC key.</param>
        /// <param name="transcriptHash">The handshake transcript hash to include.</param>
        /// <param name="serverNonce">The server nonce to include.</param>
        /// <returns>The HMAC-SHA256 server confirmation value.</returns>
        public static byte[] ComputeServerConfirmation(
            ReadOnlySpan<byte> sessionKey,
            ReadOnlySpan<byte> transcriptHash,
            ReadOnlySpan<byte> serverNonce)
        {
            var data = SessionCanonicalizer.BuildServerConfirmationBytes(transcriptHash, serverNonce);
            return HMACSHA256.HashData(sessionKey, data);
        }
    }
}
