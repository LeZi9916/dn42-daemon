using Dn42Daemon.Contracts.Validation;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Host-preserving CIDR helpers. <see cref="System.Net.IPNetwork"/> normalizes host bits away,
    /// which is wrong for interface addresses, so the address and prefix are handled separately and
    /// <see cref="NetworkRules"/> is only used as the validity gate.
    /// </summary>
    internal static class CidrValues
    {
        public static bool TryParse(string? value, out IPAddress address, out int prefixLength)
        {
            address = IPAddress.None;
            prefixLength = 0;
            if (!NetworkRules.TryParseCidr(value, out _))
            {
                return false;
            }

            var separator = value!.LastIndexOf('/');
            if (separator <= 0 || separator == value.Length - 1)
            {
                return false;
            }

            if (!IPAddress.TryParse(value[..separator], out var parsed))
            {
                return false;
            }

            if (!int.TryParse(
                value[(separator + 1)..],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var prefix))
            {
                return false;
            }

            var maximum = parsed.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            if (prefix < 0 || prefix > maximum)
            {
                return false;
            }

            address = parsed;
            prefixLength = prefix;
            return true;
        }

        public static string Format(IPAddress address, int prefixLength)
        {
            return address.ToString() + "/" + prefixLength.ToString(CultureInfo.InvariantCulture);
        }

        public static string Normalize(string value)
        {
            return TryParse(value, out var address, out var prefixLength)
                ? Format(address, prefixLength)
                : value;
        }

        public static bool IsLinkLocal(IPAddress address)
        {
            return address.IsIPv6LinkLocal;
        }
    }
}
