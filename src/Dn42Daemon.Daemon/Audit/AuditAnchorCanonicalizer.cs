using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Daemon.Audit
{
    /// <summary>
    /// Builds the canonical byte representation of an audit anchor payload for signing.
    /// </summary>
    public static class AuditAnchorCanonicalizer
    {
        /// <summary>
        /// The domain-separation prefix included in every canonical payload.
        /// </summary>
        public const string Prefix = "dn42-daemon-audit-anchor-v1";

        /// <summary>
        /// Builds the canonical UTF-8 byte representation of an audit anchor payload.
        /// </summary>
        /// <param name="payload">The payload to canonicalize.</param>
        /// <returns>The canonical bytes ready for signing.</returns>
        /// <exception cref="ArgumentNullException">Thrown when <paramref name="payload"/> is null.</exception>
        public static byte[] Build(AuditAnchorPayload payload)
        {
            ArgumentNullException.ThrowIfNull(payload);
            var builder = new StringBuilder();
            builder.Append(Prefix).Append('\n')
                .Append(payload.NodeName).Append('\n')
                .Append(payload.GeneratedAt.ToString(CultureInfo.InvariantCulture)).Append('\n')
                .Append(payload.EntryCount.ToString(CultureInfo.InvariantCulture)).Append('\n')
                .Append(payload.HeadHash).Append('\n')
                .Append(payload.LastRequestId).Append('\n')
                .Append(payload.LastTimestamp).Append('\n')
                .Append(payload.Month).Append('\n');
            return Encoding.UTF8.GetBytes(builder.ToString());
        }
    }
}
