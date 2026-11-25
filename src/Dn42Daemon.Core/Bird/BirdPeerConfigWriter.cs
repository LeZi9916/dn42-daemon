using System;
using System.Text;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Provides helper methods for bird peer config writer.
    /// </summary>
    public static class BirdPeerConfigWriter
    {
        /// <summary>
        /// Writes the bird peer config writer.
        /// </summary>
        /// <param name="peer">The peer.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static string Write(BirdPeerDefinition peer)
        {
            ArgumentNullException.ThrowIfNull(peer);
            if (string.IsNullOrWhiteSpace(peer.Name))
            {
                throw new ArgumentException("Peer name is required.", nameof(peer));
            }

            var builder = new StringBuilder();
            builder.Append("protocol bgp ").Append(peer.Name.Trim());
            if (!string.IsNullOrWhiteSpace(peer.Template))
            {
                builder.Append(" from ").Append(peer.Template.Trim());
            }

            builder.Append('\n').Append("{\n");

            if (!string.IsNullOrWhiteSpace(peer.LocalAs))
            {
                AppendStatement(builder, 1, "local as " + peer.LocalAs.Trim());
            }

            if (!string.IsNullOrWhiteSpace(peer.RemoteAddress) || !string.IsNullOrWhiteSpace(peer.RemoteAs))
            {
                AppendStatement(
                    builder,
                    1,
                    "neighbor " + peer.RemoteAddress.Trim() + " as " + peer.RemoteAs.Trim());
            }

            if (!string.IsNullOrWhiteSpace(peer.SourceAddress))
            {
                AppendStatement(builder, 1, "source address " + peer.SourceAddress.Trim());
            }

            if (!string.IsNullOrWhiteSpace(peer.Description))
            {
                AppendStatement(builder, 1, "description \"" + Escape(peer.Description) + "\"");
            }

            if (peer.Passive)
            {
                AppendStatement(builder, 1, "passive");
            }

            if (peer.Multihop)
            {
                AppendStatement(
                    builder,
                    1,
                    peer.MultihopHops is > 0
                        ? "multihop " + peer.MultihopHops.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : "multihop");
            }

            if (peer.Bfd)
            {
                AppendStatement(builder, 1, "bfd on");
            }

            if (peer.HoldTime is >= 0)
            {
                AppendStatement(builder, 1, "hold time " + peer.HoldTime.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            if (peer.KeepaliveTime is >= 0)
            {
                AppendStatement(
                    builder,
                    1,
                    "keepalive time " + peer.KeepaliveTime.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            WriteChannel(builder, "ipv4", peer.Ipv4);
            WriteChannel(builder, "ipv6", peer.Ipv6);
            WriteExtra(builder, peer.ExtraConfig, 1);

            builder.Append("}\n");
            return builder.ToString();
        }

        /// <summary>
        /// Writes the channel.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="name">The name.</param>
        /// <param name="channel">The channel.</param>
        private static void WriteChannel(StringBuilder builder, string name, BirdPeerChannel channel)
        {
            if (!channel.Enabled)
            {
                return;
            }

            builder.Append("    ").Append(name).Append('\n').Append("    {\n");
            if (!string.IsNullOrWhiteSpace(channel.Table))
            {
                AppendStatement(builder, 2, "table " + channel.Table.Trim());
            }

            if (!string.IsNullOrWhiteSpace(channel.Import))
            {
                AppendStatement(builder, 2, "import " + channel.Import.Trim());
            }

            if (!string.IsNullOrWhiteSpace(channel.Export))
            {
                AppendStatement(builder, 2, "export " + channel.Export.Trim());
            }

            WriteExtra(builder, channel.Extra, 2);
            builder.Append("    };\n");
        }

        /// <summary>
        /// Writes the extra.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="extra">The extra.</param>
        /// <param name="indent">The indent.</param>
        private static void WriteExtra(StringBuilder builder, string extra, int indent)
        {
            if (string.IsNullOrWhiteSpace(extra))
            {
                return;
            }

            foreach (var rawLine in extra.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.Length == 0)
                {
                    continue;
                }

                builder.Append(' ', indent * 4).Append(line).Append('\n');
            }
        }

        /// <summary>
        /// Appends the statement.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <param name="indent">The indent.</param>
        /// <param name="statement">The statement.</param>
        private static void AppendStatement(StringBuilder builder, int indent, string statement)
        {
            builder.Append(' ', indent * 4).Append(statement).Append(";\n");
        }

        /// <summary>
        /// Performs the escape operation.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting string.</returns>
        private static string Escape(string value)
        {
            return value
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("\"", "\\\"", StringComparison.Ordinal)
                .Replace("\r", " ", StringComparison.Ordinal)
                .Replace("\n", " ", StringComparison.Ordinal);
        }
    }
}
