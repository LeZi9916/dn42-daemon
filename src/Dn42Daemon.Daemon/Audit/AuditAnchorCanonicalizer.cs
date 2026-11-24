using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Daemon.Audit
{
    public static class AuditAnchorCanonicalizer
    {
        public const string Prefix = "dn42-daemon-audit-anchor-v1";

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
