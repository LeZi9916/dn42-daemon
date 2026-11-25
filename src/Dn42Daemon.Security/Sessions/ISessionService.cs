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
        /// <param name="request">The client handshake request to validate.</param>
        /// <param name="cancellationToken">The token used to cancel the operation.</param>
        /// <returns>A task that completes with the created session response or a failure reason.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="request"/> is <see langword="null"/>.</exception>
        /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
        Task<SessionCreationResult> CreateSessionAsync(
            SessionRequest request,
            CancellationToken cancellationToken);

        /// <summary>
        /// Looks up a live session, applying max lifetime, idle timeout and trust version checks.
        /// </summary>
        /// <param name="sessionId">The session identifier to look up.</param>
        /// <returns>The live session metadata or a failure reason.</returns>
        SessionLookupResult Lookup(ReadOnlySpan<byte> sessionId);

        /// <summary>
        /// Verifies the strict request counter and decrypts an envelope. The counter advances only
        /// when decryption and authentication succeed.
        /// </summary>
        /// <param name="sessionId">The session identifier associated with the envelope.</param>
        /// <param name="envelope">The encrypted request envelope to open.</param>
        /// <param name="method">The HTTP method bound into the envelope AAD.</param>
        /// <param name="path">The request path bound into the envelope AAD.</param>
        /// <returns>The authenticated plaintext or a failure reason.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="envelope"/> is <see langword="null"/>.</exception>
        SessionOpenResult OpenRequest(
            ReadOnlySpan<byte> sessionId,
            EncryptedEnvelope envelope,
            string method,
            string path);

        /// <summary>
        /// Encrypts a response with the next server-to-client counter.
        /// </summary>
        /// <param name="sessionId">The session identifier used to encrypt the response.</param>
        /// <param name="plaintext">The response bytes to encrypt.</param>
        /// <param name="requestId">The request identifier bound into the envelope AAD.</param>
        /// <param name="method">The HTTP method bound into the envelope AAD.</param>
        /// <param name="path">The request path bound into the envelope AAD.</param>
        /// <returns>The encrypted response envelope or a failure reason.</returns>
        SessionSealResult SealResponse(
            ReadOnlySpan<byte> sessionId,
            ReadOnlyMemory<byte> plaintext,
            string requestId,
            string method,
            string path);

        /// <summary>
        /// Removes a session and zeroizes its keys.
        /// </summary>
        /// <param name="sessionId">The session identifier to revoke.</param>
        /// <returns><see langword="true"/> when a live session was removed; otherwise, <see langword="false"/>.</returns>
        bool Revoke(ReadOnlySpan<byte> sessionId);

        /// <summary>
        /// Re-bases the session's captured trust version to the trust store's current version.
        /// Used only by the endpoint that performed an authenticated trust mutation: the acting
        /// session must be able to seal its response even though every other session is invalidated
        /// by the version bump. Returns false when the session is unknown or already expired.
        /// </summary>
        /// <param name="sessionId">The session identifier to refresh.</param>
        /// <returns><see langword="true"/> when the session was updated; otherwise, <see langword="false"/>.</returns>
        bool RefreshTrustVersion(ReadOnlySpan<byte> sessionId);

        /// <summary>
        /// Removes every session and zeroizes all keys.
        /// </summary>
        void RevokeAll();

        /// <summary>Gets the number of live sessions after expired sessions are removed.</summary>
        int ActiveSessionCount { get; }
    }
}
