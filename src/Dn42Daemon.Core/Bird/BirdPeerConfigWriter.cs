using System.Globalization;
using System.Text;

namespace Dn42Daemon.Core.Bird;

/// <summary>Writes structured BGP settings without reordering their unedited source.</summary>
public static class BirdPeerConfigWriter
{
    /// <summary>The field used for statements outside the structured form.</summary>
    internal const string ExtraField = nameof(BirdPeerDefinition.ExtraConfig);

    /// <summary>Writes a Peer from its fields and any original source retained by the parser.</summary>
    /// <param name="peer">The Peer to write.</param>
    /// <returns>A single BIRD BGP declaration.</returns>
    /// <exception cref="ArgumentNullException">The Peer is null.</exception>
    /// <exception cref="ArgumentException">A new Peer lacks a name or the raw edits require the source editor.</exception>
    public static string Write(BirdPeerDefinition peer)
    {
        ArgumentNullException.ThrowIfNull(peer);
        var fields = GetFields(peer);
        if (peer.Source is { } source)
        {
            return source.Rewrite(fields, field => field switch
            {
                nameof(BirdPeerDefinition.Passive) when !peer.Passive => "passive off;",
                nameof(BirdPeerDefinition.Bfd) when !peer.Bfd => "bfd off;",
                nameof(BirdPeerDefinition.Multihop) when !peer.Multihop => "direct;",
                nameof(BirdPeerDefinition.Ipv4) => WriteChannel("ipv4", peer.Ipv4, preserve: true),
                nameof(BirdPeerDefinition.Ipv6) => WriteChannel("ipv6", peer.Ipv6, preserve: true),
                _ => fields[field]
            });
        }

        if (fields[nameof(BirdPeerDefinition.Name)].Length == 0)
        {
            throw new ArgumentException("Peer name is required.", nameof(peer));
        }

        var header = Join("protocol bgp", fields[nameof(BirdPeerDefinition.Name)], fields[nameof(BirdPeerDefinition.Template)]);
        return WriteBlock(header, fields.Skip(2).Select(static field => field.Value), "    ", string.Empty) + "\n";
    }

    /// <summary>Projects the fields into comparable BIRD statements without source formatting.</summary>
    /// <param name="peer">The structured Peer fields.</param>
    /// <returns>The named header and body settings.</returns>
    internal static Dictionary<string, string> GetFields(BirdPeerDefinition peer)
    {
        var remoteAs = peer.RemoteAs.Trim();
        var remoteType = BirdPeerDefinition.IsNeighborType(remoteAs) ? remoteAs : peer.NeighborType.Trim();
        var asOption = BirdPeerDefinition.IsNeighborType(remoteAs) ? string.Empty : Option("as", remoteAs);
        var multihop = peer.Multihop
            ? Join("multihop", Expression(peer.MultihopExpression, peer.MultihopHops)) + ";"
            : string.Empty;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [nameof(peer.Name)] = peer.Name.Trim(),
            [nameof(peer.Template)] = Option("from", peer.Template),
            [nameof(peer.LocalAs)] = Statement("local", Join(peer.LocalAddress.Trim(), Option("port", peer.LocalPort), Option("as", peer.LocalAs))),
            [nameof(peer.RemoteAddress)] = Statement("neighbor", Join(peer.RemoteAddress.Trim(), peer.NeighborOnlink ? "onlink" : "", Option("port", peer.RemotePort), asOption, remoteType)),
            [nameof(peer.SourceAddress)] = Statement("source address", peer.SourceAddress),
            [nameof(peer.Description)] = string.IsNullOrWhiteSpace(peer.Description)
                ? string.Empty
                : "description \"" + peer.Description.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\";",
            [nameof(peer.Passive)] = peer.Passive ? "passive;" : string.Empty,
            [nameof(peer.Multihop)] = multihop,
            [nameof(peer.Bfd)] = peer.Bfd ? "bfd on;" : string.Empty,
            [nameof(peer.HoldTime)] = Statement("hold time", Expression(peer.HoldTimeExpression, peer.HoldTime)),
            [nameof(peer.KeepaliveTime)] = Statement("keepalive time", Expression(peer.KeepaliveTimeExpression, peer.KeepaliveTime)),
            [nameof(peer.Ipv4)] = WriteChannel("ipv4", peer.Ipv4, preserve: false),
            [nameof(peer.Ipv6)] = WriteChannel("ipv6", peer.Ipv6, preserve: false),
            [ExtraField] = peer.ExtraConfig.Trim()
        };
    }

    /// <summary>Projects the fields of an IPv4 or IPv6 channel for comparison.</summary>
    /// <param name="channel">The structured channel fields.</param>
    /// <returns>The named channel settings.</returns>
    internal static Dictionary<string, string> GetChannelFields(BirdPeerChannel channel)
    {
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [nameof(channel.Table)] = Statement("table", channel.Table),
            [nameof(channel.Import)] = Statement("import", channel.Import),
            [nameof(channel.Export)] = Statement("export", channel.Export),
            [ExtraField] = channel.Extra.Trim()
        };
    }

    /// <summary>Writes an enabled channel and keeps its retained source when editing.</summary>
    /// <param name="name">The channel keyword.</param>
    /// <param name="channel">The channel fields.</param>
    /// <param name="preserve">Whether to use the original statement ranges.</param>
    /// <returns>The channel statement or an empty string for a disabled channel.</returns>
    private static string WriteChannel(string name, BirdPeerChannel channel, bool preserve)
    {
        if (!channel.Enabled)
        {
            return string.Empty;
        }

        var fields = GetChannelFields(channel);
        if (preserve && channel.Source is { } source)
        {
            return source.Rewrite(fields, field => fields[field]);
        }

        return WriteBlock(name, fields.Values, "        ", "    ") + ";";
    }

    /// <summary>Formats a new block with its settings.</summary>
    /// <param name="header">The declaration preceding the opening brace.</param>
    /// <param name="settings">The settings to include in the block.</param>
    /// <param name="indent">The indentation of the settings.</param>
    /// <param name="closingIndent">The indentation of the braces.</param>
    /// <returns>The formatted declaration.</returns>
    private static string WriteBlock(string header, IEnumerable<string> settings, string indent, string closingIndent)
    {
        var builder = new StringBuilder(header).Append('\n').Append(closingIndent).Append("{\n");
        foreach (var value in settings)
        {
            if (value.Length > 0)
            {
                builder.Append(indent).Append(value).Append('\n');
            }
        }

        return builder.Append(closingIndent).Append('}').ToString();
    }

    /// <summary>Combines nonempty parts of a BIRD statement.</summary>
    /// <param name="parts">The optional syntax parts.</param>
    /// <returns>The parts separated by a space.</returns>
    private static string Join(params string[] parts)
    {
        return string.Join(' ', parts.Where(static part => part.Length > 0));
    }

    /// <summary>Formats a keyword and its value only when the value is supplied.</summary>
    /// <param name="keyword">The BIRD option keyword.</param>
    /// <param name="value">The value of the option.</param>
    /// <returns>The option text or an empty string.</returns>
    private static string Option(string keyword, string value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty : keyword + " " + value.Trim();
    }

    /// <summary>Formats an optional complete statement.</summary>
    /// <param name="keyword">The BIRD statement keyword.</param>
    /// <param name="value">The arguments.</param>
    /// <returns>The statement followed by a semicolon, or an empty string.</returns>
    private static string Statement(string keyword, string value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty : Option(keyword, value) + ";";
    }

    /// <summary>Formats a number or the original text of its expression.</summary>
    /// <param name="expression">The optional non-literal expression.</param>
    /// <param name="number">The optional literal value.</param>
    /// <returns>The value formatted for BIRD.</returns>
    private static string Expression(string expression, int? number)
    {
        return expression.Length > 0 ? expression.Trim() : number?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }
}
