using System.Net;
using System.Net.Sockets;

namespace Dn42Daemon.Contracts.Validation
{

    public static class NetworkRules
    {
        public static bool TryParseCidr(string? value, out IPNetwork network)
        {
            network = default;
            return !string.IsNullOrWhiteSpace(value) &&
                   IPNetwork.TryParse(value, out network) &&
                   network.PrefixLength >= 0;
        }

        public static bool TryParseAddress(string? value, out IPAddress address)
        {
            return IPAddress.TryParse(value, out address!);
        }

        public static bool IsValidMtu(int? mtu)
        {
            return mtu is null or (>= 576 and <= 9216);
        }

        public static bool IsValidTtl(int? ttl)
        {
            return ttl is null or (>= 1 and <= 255);
        }

        public static bool IsValidPort(int? port)
        {
            return port is null or (>= 1 and <= 65535);
        }

        public static bool IsValidWireGuardKey(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length != 44)
            {
                return false;
            }

            Span<byte> buffer = stackalloc byte[32];
            return Convert.TryFromBase64String(value, buffer, out var written) && written == 32;
        }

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
}
