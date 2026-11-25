using Dn42Daemon.Contracts.Protocol;
using System.Security.Cryptography;

namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// In-memory session state. Keys are zeroized when the session is removed.
    /// </summary>
    internal sealed class SessionRecord
    {
        /// <summary>Gets the raw session identifier.</summary>
        public required byte[] SessionId { get; init; }

        /// <summary>Gets the base64url-encoded session identifier used as the lookup key.</summary>
        public required string SessionIdText { get; init; }

        /// <summary>Gets the authenticated client identity.</summary>
        public required string ClientIdentity { get; init; }

        /// <summary>Gets the authentication method used by the client.</summary>
        public required AuthenticationMethod Method { get; init; }

        /// <summary>Gets the trust role assigned to the client.</summary>
        public required TrustRole Role { get; init; }

        /// <summary>Gets the client-to-server encryption key.</summary>
        public required byte[] RequestKey { get; init; }

        /// <summary>Gets the server-to-client encryption key.</summary>
        public required byte[] ResponseKey { get; init; }

        /// <summary>Gets the time when the session was created.</summary>
        public required DateTimeOffset CreatedAt { get; init; }

        /// <summary>Gets the absolute expiration time of the session.</summary>
        public required DateTimeOffset ExpiresAt { get; init; }

        /// <summary>
        /// Trust store version captured when the session was created. It is normally immutable; only
        /// <see cref="SessionService.RefreshTrustVersion"/> re-bases it for the single session that
        /// performed an authenticated trust mutation, so that session can seal its own response
        /// while every other session is still invalidated by the version change.
        /// </summary>
        public required string TrustVersion { get; set; }

        /// <summary>Gets the lock object that serializes envelope operations for this session.</summary>
        public object Gate { get; } = new();

        /// <summary>Gets or sets the next accepted client-to-server counter.</summary>
        public long NextRequestCounter { get; set; }

        /// <summary>Gets or sets the next server-to-client counter to use.</summary>
        public long NextResponseCounter { get; set; }

        /// <summary>Gets or sets the time of the last successful session activity.</summary>
        public DateTimeOffset LastActivityAt { get; set; }

        /// <summary>Overwrites both session keys with zeros.</summary>
        public void ZeroizeKeys()
        {
            CryptographicOperations.ZeroMemory(RequestKey);
            CryptographicOperations.ZeroMemory(ResponseKey);
        }
    }
}
