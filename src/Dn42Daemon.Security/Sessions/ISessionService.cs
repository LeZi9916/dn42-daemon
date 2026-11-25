using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// Server-side session handling: handshake creation, lookup with expiry and trust invalidation,
    /// strict request counters and response counters.
    /// </summary>
    public interface ISessionService
    {
        /// <summary>
        /// Validates and accepts a client handshake. On success the returned response contains the
        /// server nonce and confirmation HMAC; the session key is retained in memory only.
        /// </summary>
        Task<SessionCreationResult> CreateSessionAsync(
            SessionRequest request,
            CancellationToken cancellationToken);

        /// <summary>
        /// Looks up a live session, applying max lifetime, idle timeout and trust version checks.
        /// </summary>
        SessionLookupResult Lookup(ReadOnlySpan<byte> sessionId);

        /// <summary>
        /// Verifies the strict request counter and decrypts an envelope. The counter advances only
        /// when decryption and authentication succeed.
        /// </summary>
        SessionOpenResult OpenRequest(
            ReadOnlySpan<byte> sessionId,
            EncryptedEnvelope envelope,
            string method,
            string path);

        /// <summary>
        /// Encrypts a response with the next server-to-client counter.
        /// </summary>
        SessionSealResult SealResponse(
            ReadOnlySpan<byte> sessionId,
            ReadOnlyMemory<byte> plaintext,
            string requestId,
            string method,
            string path);

        /// <summary>
        /// Removes a session and zeroizes its keys.
        /// </summary>
        bool Revoke(ReadOnlySpan<byte> sessionId);

        /// <summary>
        /// Re-bases the session's captured trust version to the trust store's current version.
        /// Used only by the endpoint that performed an authenticated trust mutation: the acting
        /// session must be able to seal its response even though every other session is invalidated
        /// by the version bump. Returns false when the session is unknown or already expired.
        /// </summary>
        bool RefreshTrustVersion(ReadOnlySpan<byte> sessionId);

        /// <summary>
        /// Removes every session and zeroizes all keys.
        /// </summary>
        void RevokeAll();

        int ActiveSessionCount { get; }
    }
}
