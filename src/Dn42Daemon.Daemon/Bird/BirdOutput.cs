using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Daemon.Bird;

/// <summary>Parses the payloads of the BIRD commands used by Looking Glass.</summary>
internal static class BirdOutput
{
    /// <summary>Reads router identity and status from a complete CLI reply.</summary>
    /// <param name="reply">Reply to the status command.</param>
    /// <returns>The structured router status.</returns>
    /// <exception cref="BirdCommandException">The status reply does not contain a BIRD version.</exception>
    public static BirdStatusSnapshot ParseStatus(BirdCliReply reply)
    {
        var version = reply.Lines.FirstOrDefault(static line => line.Code == 1000).Text;
        var routerId = FindValue(reply.Lines, "Router ID is ");
        if (string.IsNullOrWhiteSpace(version) || routerId.Length == 0)
        {
            throw new BirdCommandException("BIRD returned an incomplete status report.");
        }

        return new BirdStatusSnapshot
        {
            Version = version,
            RouterId = routerId,
            ServerTime = FindValue(reply.Lines, "Current server time is "),
            LastReconfiguration = FindValue(reply.Lines, "Last reconfiguration on "),
            Uptime = reply.Message,
            Raw = FormatRaw(reply)
        };
    }

    /// <summary>Groups protocol summaries and detail lines while preserving their BIRD order.</summary>
    /// <param name="reply">Reply to the verbose protocols command.</param>
    /// <returns>The protocol table captured in the current batch.</returns>
    /// <exception cref="BirdCommandException">BIRD returned a malformed protocol row.</exception>
    public static BirdProtocolTable ParseProtocols(BirdCliReply reply)
    {
        var protocols = new List<BirdProtocolEntry>();
        var heading = string.Empty;
        var start = -1;
        for (var index = 0; index < reply.Lines.Count; index++)
        {
            var line = reply.Lines[index];
            if (line.Code == 2002)
            {
                heading = line.Text;
            }
            else if (line.Code == 1002)
            {
                if (start >= 0)
                {
                    protocols.Add(ParseProtocol(reply.Lines, start, index));
                }

                start = index;
            }
        }

        if (start >= 0)
        {
            protocols.Add(ParseProtocol(reply.Lines, start, reply.Lines.Count));
        }

        return new BirdProtocolTable(heading, protocols);
    }

    /// <summary>Reads one protocol row and its BGP-specific fields.</summary>
    /// <param name="lines">Payload of the protocol table.</param>
    /// <param name="start">Index of the protocol summary line.</param>
    /// <param name="end">First line outside this protocol's record.</param>
    /// <returns>A row and its raw detail lines.</returns>
    /// <exception cref="BirdCommandException">A protocol row lacks its required columns.</exception>
    private static BirdProtocolEntry ParseProtocol(List<BirdCliLine> lines, int start, int end)
    {
        var summary = lines[start].Text;
        var columns = summary.Split(' ', 5, StringSplitOptions.RemoveEmptyEntries);
        if (columns.Length < 4)
        {
            throw new BirdCommandException("BIRD returned an invalid protocol row.");
        }

        var sinceAndInfo = columns.Length == 5 ? columns[4].TrimStart() : string.Empty;
        // BIRD reserves at least 12 characters for the time, then adds a two-space separator.
        var separator = sinceAndInfo.Length > 12 ? sinceAndInfo.IndexOf("  ", 12, StringComparison.Ordinal) : -1;
        var since = separator < 0 ? sinceAndInfo.TrimEnd() : sinceAndInfo[..separator].TrimEnd();
        var info = separator < 0 ? string.Empty : sinceAndInfo[(separator + 2)..].Trim();
        var details = lines.GetRange(start + 1, end - start - 1);
        var bgp = columns[1].Equals("BGP", StringComparison.Ordinal);
        var address = bgp ? FindValue(details, "Neighbor address:") : string.Empty;
        var state = bgp ? FindValue(details, "BGP state:") : string.Empty;
        var asn = bgp ? FindValue(details, "Neighbor AS:") : string.Empty;
        return new BirdProtocolEntry(summary, details, columns[0], columns[1], columns[2], columns[3], since, info,
            address.Length == 0 ? null : address,
            uint.TryParse(asn, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null,
            state.Length == 0 ? null : state);
    }

    /// <summary>Builds route records from headers, next hops and extended attributes.</summary>
    /// <param name="reply">Reply to a verbose route query.</param>
    /// <returns>Complete route records in the order returned by BIRD.</returns>
    public static List<BirdRouteRow> ParseRoutes(BirdCliReply reply)
    {
        var routes = new List<BirdRouteRow>();
        var prefix = string.Empty;
        var start = -1;
        for (var index = 0; index < reply.Lines.Count; index++)
        {
            if (!reply.Lines[index].IsRouteStart)
            {
                continue;
            }

            if (start >= 0)
            {
                AppendRoute(reply.Lines, start, index, routes, ref prefix);
            }

            start = index;
        }

        if (start >= 0)
        {
            AppendRoute(reply.Lines, start, reply.Lines.Count, routes, ref prefix);
        }

        return routes;
    }

    /// <summary>Appends one route and tracks its prefix for alternate paths.</summary>
    /// <param name="lines">Payload of the route query.</param>
    /// <param name="start">Index of the route header.</param>
    /// <param name="end">First line outside this route's record.</param>
    /// <param name="routes">Destination for parsed routes.</param>
    /// <param name="prefix">Last prefix printed by BIRD in the current table.</param>
    private static void AppendRoute(
        List<BirdCliLine> lines, int start, int end, List<BirdRouteRow> routes, ref string prefix)
    {
        var text = lines[start].Text;
        var sourceStart = text.IndexOf(" [", StringComparison.Ordinal);
        var sourceEnd = text.IndexOf(']', sourceStart + 2);
        if (sourceEnd < 0)
        {
            return;
        }

        var columns = text[..sourceStart].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (columns.Length < 1)
        {
            return;
        }

        // An alternate route to the same prefix has an empty prefix column.
        if (!char.IsWhiteSpace(text[0]))
        {
            prefix = NetworkRules.TryParseCidr(columns[0], out _) ? columns[0] : string.Empty;
        }

        if (prefix.Length == 0)
        {
            return;
        }

        var source = text[(sourceStart + 2)..sourceEnd];
        var timeStart = source.IndexOf(' ');
        var since = timeStart < 0 ? string.Empty : source[(timeStart + 1)..];
        var from = since.IndexOf(" from ", StringComparison.Ordinal);
        if (from >= 0)
        {
            since = since[..from];
        }

        var nextHops = new List<string>();
        var bgpNextHop = string.Empty;
        var asPath = string.Empty;
        var communities = new List<string>();
        var readingCommunities = false;
        for (var index = start + 1; index < end; index++)
        {
            var detail = lines[index].Text.Trim();
            var parts = detail.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (lines[index].Code == 1007 && parts.Length >= 2 && parts[0] is "via" or "dev")
            {
                nextHops.Add(parts[1]);
                continue;
            }

            if (lines[index].Code != 1012)
            {
                continue;
            }

            if (lines[index].Text.StartsWith("\t\t", StringComparison.Ordinal))
            {
                if (readingCommunities)
                {
                    communities.Add(detail);
                }

                continue;
            }

            readingCommunities = false;
            var colon = detail.IndexOf(':');
            if (colon < 0)
            {
                continue;
            }

            var name = detail[..colon].ToLowerInvariant();
            var value = detail[(colon + 1)..].Trim();
            switch (name)
            {
                case "bgp.as_path" or "bgp_path":
                    asPath = value;
                    break;
                case "bgp.next_hop" or "bgp_next_hop":
                    bgpNextHop = value;
                    break;
                case "bgp.community" or "bgp.ext_community" or "bgp.large_community"
                    or "bgp_community" or "bgp_ext_community" or "bgp_large_community":
                    readingCommunities = true;
                    communities.Add(value);
                    break;
            }
        }

        var metric = text.IndexOf('(', sourceEnd + 1);
        var metricEnd = metric < 0 ? -1 : text.IndexOf(')', metric + 1);
        routes.Add(new BirdRouteRow
        {
            Prefix = prefix,
            Type = columns[^1],
            Since = since,
            Metric = metricEnd < 0 ? string.Empty : text[(metric + 1)..metricEnd],
            NextHop = nextHops.Count == 0 ? bgpNextHop : string.Join(", ", nextHops),
            AsPath = asPath,
            Communities = string.Join(' ', communities)
        });
    }

    /// <summary>Formats BIRD's text without its wire framing.</summary>
    /// <param name="reply">The decoded reply.</param>
    /// <returns>Printable text for the raw response field.</returns>
    public static string FormatRaw(BirdCliReply reply)
    {
        var output = new StringBuilder();
        foreach (var line in reply.Lines)
        {
            output.Append(line.Text).Append('\n');
        }

        if (reply.Message.Length > 0)
        {
            output.Append(reply.Message).Append('\n');
        }

        return output.ToString();
    }

    /// <summary>Finds a labeled value in a CLI payload.</summary>
    /// <param name="lines">The payload lines to search.</param>
    /// <param name="label">The label preceding the value.</param>
    /// <returns>The stripped value, or an empty string when unavailable.</returns>
    private static string FindValue(List<BirdCliLine> lines, string label)
    {
        foreach (var line in lines)
        {
            var text = line.Text.TrimStart();
            if (text.StartsWith(label, StringComparison.Ordinal))
            {
                return text[label.Length..].Trim();
            }
        }

        return string.Empty;
    }
}

/// <summary>A cached protocol table with its original column heading.</summary>
/// <param name="Heading">The heading from the BIRD reply.</param>
/// <param name="Protocols">Protocol records in the order they were collected.</param>
internal sealed record BirdProtocolTable(string Heading, List<BirdProtocolEntry> Protocols);

/// <summary>A parsed protocol summary and its associated detail payload.</summary>
/// <param name="Summary">The original summary line.</param>
/// <param name="Details">Detail lines for this protocol.</param>
/// <param name="Name">Protocol instance name.</param>
/// <param name="Kind">Protocol implementation type.</param>
/// <param name="Table">Main table shown by BIRD.</param>
/// <param name="State">Protocol status.</param>
/// <param name="Since">When the protocol entered its current state.</param>
/// <param name="Info">Additional information from the summary.</param>
/// <param name="NeighborAddress">The address of a BGP neighbor, when present.</param>
/// <param name="NeighborAsn">The ASN of a BGP neighbor, when present.</param>
/// <param name="BgpState">The BGP session state, when present.</param>
internal sealed record BirdProtocolEntry(
    string Summary, List<BirdCliLine> Details, string Name, string Kind, string Table, string State, string Since, string Info,
    string? NeighborAddress, uint? NeighborAsn, string? BgpState)
{
    /// <summary>Projects this entry to the public protocol contract.</summary>
    /// <param name="includeBgp">Whether to include structured BGP details.</param>
    /// <returns>The protocol row for the response.</returns>
    public BirdProtocolRow ToRow(bool includeBgp)
    {
        return new BirdProtocolRow
        {
            Name = Name,
            Proto = Kind,
            Table = Table,
            State = State,
            Since = Since,
            Info = Info,
            NeighborAddress = includeBgp ? NeighborAddress : null,
            NeighborAsn = includeBgp ? NeighborAsn : null,
            BgpState = includeBgp ? BgpState : null
        };
    }
}
