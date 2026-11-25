namespace Dn42Daemon.Contracts.Models
{
    public sealed class AckResponse
    {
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
