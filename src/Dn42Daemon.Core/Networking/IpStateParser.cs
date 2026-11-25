using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Text.Json;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Parses the JSON emitted by <c>ip -j link show</c> and <c>ip -j addr show</c> into a
    /// <see cref="NetworkInterfaceState"/>.
    /// </summary>
    internal static class IpStateParser
    {
        /// <summary>
        /// Parses the ip state parser.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <param name="linkJson">The link json.</param>
        /// <param name="addressJson">The address json.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static NetworkInterfaceState Parse(
            InterfaceDesired desired,
            string? linkJson,
            string? addressJson)
        {
            ArgumentNullException.ThrowIfNull(desired);

            var links = Deserialize(linkJson, NetworkingJsonContext.Default.ListIpLinkShowEntry);
            if (links.Count == 0)
            {
                return new NetworkInterfaceState
                {
                    Name = desired.Name,
                    Kind = desired.Kind,
                    Exists = false
                };
            }

            var link = links[0];
            var kind = ResolveKind(desired, link);
            var addresses = ParseAddresses(addressJson);
            var managed = ComputeManagedAddresses(desired, kind, addresses);

            return new NetworkInterfaceState
            {
                Name = desired.Name,
                Kind = kind,
                Exists = true,
                Up = IsUp(link.Flags),
                Mtu = link.Mtu,
                Addresses = addresses,
                ManagedAddresses = managed
            };
        }

        /// <summary>
        /// Computes the managed addresses.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <param name="liveKind">The live kind.</param>
        /// <param name="addresses">The addresses.</param>
        /// <returns>The resulting collection.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static List<string> ComputeManagedAddresses(
            InterfaceDesired desired,
            InterfaceKind liveKind,
            IReadOnlyList<string> addresses)
        {
            ArgumentNullException.ThrowIfNull(desired);
            ArgumentNullException.ThrowIfNull(addresses);

            var owned = new HashSet<string>(StringComparer.Ordinal);
            foreach (var address in desired.Addresses)
            {
                if (address.Owned && CidrValues.TryParse(address.Cidr, out var parsed, out var prefixLength))
                {
                    owned.Add(CidrValues.Format(parsed, prefixLength));
                }
            }

            var result = new List<string>();
            foreach (var address in addresses)
            {
                if (!CidrValues.TryParse(address, out var parsed, out _) || CidrValues.IsLinkLocal(parsed))
                {
                    continue;
                }

                if (liveKind != InterfaceKind.Physical || owned.Contains(CidrValues.Normalize(address)))
                {
                    result.Add(address);
                }
            }

            return result;
        }

        /// <summary>
        /// Determines whether up.
        /// </summary>
        /// <param name="flags">The flags.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsUp(List<string>? flags)
        {
            if (flags is null)
            {
                return false;
            }

            foreach (var flag in flags)
            {
                if (string.Equals(flag, "UP", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Resolves the kind.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <param name="link">The link.</param>
        /// <returns>The result of the operation.</returns>
        private static InterfaceKind ResolveKind(InterfaceDesired desired, IpLinkShowEntry link)
        {
            var infoKind = link.LinkInfo?.InfoKind;
            if (string.Equals(infoKind, "dummy", StringComparison.OrdinalIgnoreCase))
            {
                return desired.Kind == InterfaceKind.Anycast ? InterfaceKind.Anycast : InterfaceKind.Dummy;
            }

            return InterfaceKind.Physical;
        }

        /// <summary>
        /// Parses the addresses.
        /// </summary>
        /// <param name="addressJson">The address json.</param>
        /// <returns>The resulting collection.</returns>
        private static List<string> ParseAddresses(string? addressJson)
        {
            var entries = Deserialize(addressJson, NetworkingJsonContext.Default.ListIpAddressShowEntry);
            var result = new List<string>();
            if (entries.Count == 0)
            {
                return result;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var info in entries[0].AddressInfo ?? [])
            {
                if (info.PrefixLength is not int prefixLength ||
                    prefixLength < 0 ||
                    string.IsNullOrWhiteSpace(info.Local))
                {
                    continue;
                }

                if (!NetworkRules.TryParseAddress(info.Local, out var address))
                {
                    continue;
                }

                var maximum = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? 32 : 128;
                if (prefixLength > maximum)
                {
                    continue;
                }

                var formatted = CidrValues.Format(address, prefixLength);
                if (seen.Add(formatted))
                {
                    result.Add(formatted);
                }
            }

            result.Sort(StringComparer.Ordinal);
            return result;
        }

        /// <summary>
        /// Performs the deserialize operation.
        /// </summary>
        /// <param name="json">The json.</param>
        /// <param name="typeInfo">The type info.</param>
        /// <exception cref="NetworkManagementException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private static List<T> Deserialize<T>(
            string? json,
            System.Text.Json.Serialization.Metadata.JsonTypeInfo<List<T>> typeInfo)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return [];
            }

            try
            {
                return JsonSerializer.Deserialize(json, typeInfo) ?? [];
            }
            catch (JsonException exception)
            {
                throw new NetworkManagementException("Unable to parse 'ip' JSON output.", exception);
            }
        }
    }
}
