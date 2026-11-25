namespace Dn42Daemon.Client
{
    /// <summary>
    /// Holds the negotiated session keys and counters for an active connection to a daemon.
    /// </summary>
    internal sealed class ClientSession
    {
        /// <summary>
        /// Gets the session identifier established during the handshake.
        /// </summary>
        public required byte[] SessionId { get; init; }

        /// <summary>
        /// Gets the symmetric key used to encrypt client-to-server envelopes.
        /// </summary>
        public required byte[] RequestKey { get; init; }

        /// <summary>
        /// Gets the symmetric key used to decrypt server-to-client envelopes.
        /// </summary>
        public required byte[] ResponseKey { get; init; }

        /// <summary>
        /// Gets or sets the counter used for the next client request envelope.
        /// </summary>
        public long NextRequestCounter { get; set; }

        /// <summary>
        /// Gets or sets the counter expected for the next server response envelope.
        /// </summary>
        public long NextResponseCounter { get; set; }
    }
}
