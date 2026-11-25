namespace Dn42Daemon.Contracts.Models
{
    /// <summary>
    /// Configuration options for submitting signed audit anchors.
    /// </summary>
    public sealed class AuditAnchorOptions
    {
        /// <summary>
        /// Gets or initializes whether audit anchoring is enabled.
        /// </summary>
        public bool Enabled { get; init; }

        /// <summary>
        /// Gets or initializes the remote anchor endpoint, if configured.
        /// </summary>
        public string? Endpoint { get; init; }

        /// <summary>
        /// Gets or initializes the bearer token used to authenticate with the anchor endpoint.
        /// </summary>
        public string? BearerToken { get; init; }

        /// <summary>
        /// Gets or initializes the interval between anchor submissions in seconds.
        /// </summary>
        public int IntervalSeconds { get; init; } = 300;

        /// <summary>
        /// Gets or initializes the HTTP timeout for anchor submissions in seconds.
        /// </summary>
        public int TimeoutSeconds { get; init; } = 15;

        /// <summary>
        /// Gets or initializes the maximum number of pending anchors to retain.
        /// </summary>
        public int MaxPending { get; init; } = 100;
    }

    /// <summary>
    /// Payload describing the current head of the audit hash chain.
    /// </summary>
    public sealed class AuditAnchorPayload
    {
        /// <summary>
        /// Gets or initializes the payload schema version.
        /// </summary>
        public int V { get; init; } = 1;

        /// <summary>
        /// Gets or initializes the node name.
        /// </summary>
        public required string NodeName { get; init; }

        /// <summary>
        /// Gets or initializes the Unix timestamp when the payload was generated.
        /// </summary>
        public long GeneratedAt { get; init; }

        /// <summary>
        /// Gets or initializes the number of audit entries in the chain.
        /// </summary>
        public long EntryCount { get; init; }

        /// <summary>
        /// Gets or initializes the hash of the head audit entry.
        /// </summary>
        public required string HeadHash { get; init; }

        /// <summary>
        /// Gets or initializes the request ID of the head audit entry.
        /// </summary>
        public required string LastRequestId { get; init; }

        /// <summary>
        /// Gets or initializes the timestamp of the head audit entry.
        /// </summary>
        public required string LastTimestamp { get; init; }

        /// <summary>
        /// Gets or initializes the audit log month covered by this payload.
        /// </summary>
        public required string Month { get; init; }
    }

    /// <summary>
    /// Signed document wrapping an audit anchor payload.
    /// </summary>
    public sealed class AuditAnchorDocument
    {
        /// <summary>
        /// Gets or initializes the audit anchor payload.
        /// </summary>
        public required AuditAnchorPayload Payload { get; init; }

        /// <summary>
        /// Gets or initializes the fingerprint of the key that signed the payload.
        /// </summary>
        public required string SigningFingerprint { get; init; }

        /// <summary>
        /// Gets or initializes the signature over the serialized payload.
        /// </summary>
        public byte[] Signature { get; init; } = [];
    }
}
