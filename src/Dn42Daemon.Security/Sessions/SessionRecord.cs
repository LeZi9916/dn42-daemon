using Dn42Daemon.Contracts.Protocol;
using System.Security.Cryptography;

namespace Dn42Daemon.Security.Sessions
{
    /// <summary>
    /// In-memory session state. Keys are zeroized when the session is removed.
    /// </summary>
    internal sealed class SessionRecord
    {
        public required byte[] SessionId { get; init; }

        public required string SessionIdText { get; init; }

        public required string ClientIdentity { get; init; }

        public required AuthenticationMethod Method { get; init; }

        public required TrustRole Role { get; init; }

        public required byte[] RequestKey { get; init; }

        public required byte[] ResponseKey { get; init; }

        public required DateTimeOffset CreatedAt { get; init; }

        public required DateTimeOffset ExpiresAt { get; init; }

        public required string TrustVersion { get; init; }

        public object Gate { get; } = new();

        public long NextRequestCounter { get; set; }

        public long NextResponseCounter { get; set; }

        public DateTimeOffset LastActivityAt { get; set; }

        public void ZeroizeKeys()
        {
            CryptographicOperations.ZeroMemory(RequestKey);
            CryptographicOperations.ZeroMemory(ResponseKey);
        }
    }
}
