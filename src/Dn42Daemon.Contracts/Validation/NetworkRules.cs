using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Dn42Daemon.Contracts.Validation;


/// <summary>
/// Validation helpers for network addresses and numeric values.
/// </summary>
public static class NetworkRules
{
    /// <summary>
    /// Attempts to parse a CIDR string into an IP network.
    /// </summary>
    /// <param name="value">The CIDR string to parse.</param>
    /// <param name="network">When this method returns true, contains the parsed network; otherwise, the default value.</param>
    /// <returns>True if parsing succeeded; otherwise, false.</returns>
    public static bool TryParseCidr(string? value, out IPNetwork network)
    {
        network = default;
        return !string.IsNullOrWhiteSpace(value) &&
               IPNetwork.TryParse(value, out network) &&
               network.PrefixLength >= 0;
    }

    /// <summary>
    /// Attempts to parse an IP address string.
    /// </summary>
    /// <param name="value">The address string to parse.</param>
    /// <param name="address">When this method returns true, contains the parsed address; otherwise, null.</param>
    /// <returns>True if parsing succeeded; otherwise, false.</returns>
    public static bool TryParseAddress(string? value, out IPAddress address)
    {
        return IPAddress.TryParse(value, out address!);
    }

    /// <summary>
    /// Checks whether an MTU value is within the supported range.
    /// </summary>
    /// <param name="mtu">The MTU value to validate, or null if unset.</param>
    /// <returns>True if the value is null or within the supported range; otherwise, false.</returns>
    public static bool IsValidMtu(int? mtu)
    {
        return mtu is null or (>= 576 and <= 9216);
    }

    /// <summary>
    /// Checks whether a TTL value is within the valid range.
    /// </summary>
    /// <param name="ttl">The TTL value to validate, or null if unset.</param>
    /// <returns>True if the value is null or between 1 and 255; otherwise, false.</returns>
    public static bool IsValidTtl(int? ttl)
    {
        return ttl is null or (>= 1 and <= 255);
    }

    /// <summary>
    /// Checks whether a port number is within the valid range.
    /// </summary>
    /// <param name="port">The port number to validate, or null if unset.</param>
    /// <returns>True if the value is null or between 1 and 65535; otherwise, false.</returns>
    public static bool IsValidPort(int? port)
    {
        return port is null or (>= 1 and <= 65535);
    }

    /// <summary>Parses a WireGuard firewall mark in decimal, hexadecimal, or the disabled form.</summary>
    /// <param name="value">The text to parse.</param>
    /// <param name="mark">The parsed mark, with zero representing the disabled state.</param>
    /// <returns>Whether the value is a supported firewall mark.</returns>
    public static bool TryParseWireGuardFwMark(ReadOnlySpan<char> value, out uint mark)
    {
        value = value.Trim();
        if (value.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            mark = 0;
            return true;
        }

        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return uint.TryParse(value[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out mark);
        }

        return uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out mark);
    }

    /// <summary>
    /// Checks whether a string is a valid base64-encoded 32-byte WireGuard key.
    /// </summary>
    /// <param name="value">The key string to validate.</param>
    /// <returns>True if the string is a valid WireGuard key; otherwise, false.</returns>
    public static bool IsValidWireGuardKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 44)
        {
            return false;
        }

        Span<byte> buffer = stackalloc byte[32];
        return Convert.TryFromBase64String(value, buffer, out var written) && written == 32;
    }

    /// <summary>
    /// Attempts to parse a host and port endpoint string.
    /// </summary>
    /// <param name="value">The endpoint string in host:port form.</param>
    /// <param name="host">When this method returns true, contains the host name or IP address; otherwise, an empty string.</param>
    /// <param name="port">When this method returns true, contains the port number; otherwise, zero.</param>
    /// <returns>True if parsing succeeded; otherwise, false.</returns>
    public static bool TryParseEndpoint(string? value, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var separator = value.LastIndexOf(':');
        if (separator <= 0 || separator == value.Length - 1)
        {
            return false;
        }

        host = value[..separator].Trim('[', ']');
        if (!int.TryParse(value[(separator + 1)..], out port) || port is < 1 or > 65535)
        {
            return false;
        }

        if (IPAddress.TryParse(host, out var address))
        {
            return address.AddressFamily is AddressFamily.InterNetwork or AddressFamily.InterNetworkV6;
        }

        return PathRules.IsValidDnsName(host);
    }
}
