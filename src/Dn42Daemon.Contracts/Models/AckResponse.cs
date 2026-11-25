namespace Dn42Daemon.Contracts.Models
{
    /// <summary>
    /// Represents a generic success acknowledgement for operations without a result payload.
    /// </summary>
    public sealed class AckResponse
    {
        /// <summary>
        /// Gets or initializes a value indicating whether the operation succeeded.
        /// </summary>
        public bool Ok { get; init; } = true;
    }

    /// <summary>
    /// Body for encrypted endpoints that take no parameters. The session protocol always carries a
    /// JSON body, so request-less operations send <c>{}</c> of this type.
    /// </summary>
    public sealed class EmptyRequest
    {
    }
}
