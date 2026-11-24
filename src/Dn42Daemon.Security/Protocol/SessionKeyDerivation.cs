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

        private static readonly byte[] s_requestInfo = Encoding.UTF8.GetBytes(ProtocolConstants.C2sInfo);
        private static readonly byte[] s_responseInfo = Encoding.UTF8.GetBytes(ProtocolConstants.S2cInfo);

        /// <summary>
        /// HKDF-SHA256(sessionKey, salt = transcriptHash, info = "dn42-daemon/v1/c2s", 32 bytes).
        /// </summary>
        public static byte[] DeriveRequestKey(ReadOnlySpan<byte> sessionKey, ReadOnlySpan<byte> transcriptHash)
        {
            var key = new byte[KeyBytes];
            HKDF.DeriveKey(HashAlgorithmName.SHA256, sessionKey, key, transcriptHash, s_requestInfo);
            return key;
        }

        /// <summary>
        /// HKDF-SHA256(sessionKey, salt = transcriptHash, info = "dn42-daemon/v1/s2c", 32 bytes).
        /// </summary>
        public static byte[] DeriveResponseKey(ReadOnlySpan<byte> sessionKey, ReadOnlySpan<byte> transcriptHash)
        {
            var key = new byte[KeyBytes];
            HKDF.DeriveKey(HashAlgorithmName.SHA256, sessionKey, key, transcriptHash, s_responseInfo);
            return key;
        }

        /// <summary>
        /// HMAC-SHA256(sessionKey, "server-confirm\n" + base64url(transcriptHash) + "\n" + base64url(serverNonce)).
        /// </summary>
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
