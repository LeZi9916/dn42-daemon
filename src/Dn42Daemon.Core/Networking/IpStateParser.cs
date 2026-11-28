using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Text.Json;

namespace Dn42Daemon.Core.Networking;

/// <summary>
/// Parses interface state from the JSON emitted by <c>ip link</c> and <c>ip addr</c>.
/// </summary>
internal static class IpStateParser
{
    /// <summary>
    /// Parses the result of separate link and address queries for a configured interface.
    /// </summary>
    /// <param name="desired">The interface declaration used to resolve kind and address ownership.</param>
    /// <param name="linkJson">The JSON output of the link query.</param>
    /// <param name="addressJson">The JSON output of the address query.</param>
    /// <returns>The live interface state or a state indicating that the interface is missing.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="desired"/> is null.</exception>
    /// <exception cref="NetworkManagementException">The command output contains invalid JSON.</exception>
    public static NetworkInterfaceState Parse(
        InterfaceDesired desired,
        string? linkJson,
        string? addressJson)
    {
        ArgumentNullException.ThrowIfNull(desired);

        var link = Deserialize(linkJson)?.FirstOrDefault();
        if (link is null)
        {
            return CreateMissingState(desired);
        }

        var addressEntry = Deserialize(addressJson)?.FirstOrDefault();
        return CreateLiveState(desired.Name, link, addressEntry?.AddressInfo, desired);
    }

    /// <summary>
    /// Reads all kernel interfaces and adds a missing state for each absent configured interface.
    /// </summary>
    /// <param name="json">The JSON output of the detailed address query.</param>
    /// <param name="desiredInterfaces">The interface declarations from the applied configuration.</param>
    /// <returns>One interface state per device name.</returns>
    /// <exception cref="ArgumentException">The declarations contain duplicate interface names.</exception>
    /// <exception cref="NetworkManagementException">The output is invalid or contains missing or duplicate device names.</exception>
    public static List<NetworkInterfaceState> ParseAll(string json, IReadOnlyList<InterfaceDesired> desiredInterfaces)
    {
        var links = Deserialize(json)
            ?? throw new NetworkManagementException("The 'ip' JSON output does not contain an interface array.");
        var desiredByName = desiredInterfaces.ToDictionary(static item => item.Name, StringComparer.Ordinal);
        var states = new Dictionary<string, NetworkInterfaceState>(StringComparer.Ordinal);

        foreach (var link in links)
        {
            if (link?.IfName is not { Length: > 0 } name)
            {
                throw new NetworkManagementException("The 'ip' JSON output contains an interface without a name.");
            }

            var live = CreateLiveState(name, link, link.AddressInfo, desiredByName.GetValueOrDefault(name));
            if (!states.TryAdd(name, live))
            {
                throw new NetworkManagementException("The 'ip' JSON output contains duplicate interface names.");
            }
        }

        foreach (var desired in desiredByName.Values)
        {
            if (!states.ContainsKey(desired.Name))
            {
                states.Add(desired.Name, CreateMissingState(desired));
            }
        }

        return [.. states.Values];
    }

    /// <summary>
    /// Builds a state for a configured interface that is missing from the node.
    /// </summary>
    /// <param name="desired">The declaration of the missing interface.</param>
    /// <returns>The missing interface state with its configured name and kind.</returns>
    public static NetworkInterfaceState CreateMissingState(InterfaceDesired desired)
    {
        return new NetworkInterfaceState
        {
            Name = desired.Name,
            Kind = desired.Kind,
            Exists = false
        };
    }

    /// <summary>
    /// Builds the live state for a kernel interface and resolves any configured address ownership.
    /// </summary>
    /// <param name="name">The interface name.</param>
    /// <param name="link">The kernel link details.</param>
    /// <param name="addressInfo">The address entries reported for the interface.</param>
    /// <param name="desired">The matching declaration, if the interface is configured.</param>
    /// <returns>The observed interface state.</returns>
    private static NetworkInterfaceState CreateLiveState(
        string name,
        IpLinkShowEntry link,
        List<IpAddressInfoEntry>? addressInfo,
        InterfaceDesired? desired)
    {
        var kind = ResolveKind(link, desired);
        var addresses = ParseAddresses(addressInfo);
        return new NetworkInterfaceState
        {
            Name = name,
            Kind = kind,
            Exists = true,
            Up = IsUp(link.Flags),
            Mtu = link.Mtu,
            LinkKind = link.LinkInfo?.InfoKind,
            LinkType = link.LinkType,
            OperationalState = link.OperState,
            Addresses = addresses,
            ManagedAddresses = desired is null ? [] : ComputeManagedAddresses(desired, kind, addresses)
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
    /// Resolves the interface kind from the kernel link and its optional declaration.
    /// </summary>
    /// <param name="link">The kernel link details.</param>
    /// <param name="desired">The optional declaration that distinguishes anycast from dummy.</param>
    /// <returns>The interface kind supported by the API.</returns>
    private static InterfaceKind ResolveKind(IpLinkShowEntry link, InterfaceDesired? desired)
    {
        var infoKind = link.LinkInfo?.InfoKind;
        if (string.Equals(infoKind, "dummy", StringComparison.OrdinalIgnoreCase))
        {
            return desired?.Kind == InterfaceKind.Anycast ? InterfaceKind.Anycast : InterfaceKind.Dummy;
        }

        return InterfaceKind.Physical;
    }

    /// <summary>
    /// Normalizes and deduplicates the IPv4 and IPv6 addresses for one interface.
    /// </summary>
    /// <param name="addressInfo">The address entries reported by the kernel.</param>
    /// <returns>Sorted interface addresses in CIDR notation.</returns>
    private static List<string> ParseAddresses(List<IpAddressInfoEntry>? addressInfo)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in addressInfo ?? [])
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
    /// Deserializes a JSON array of interfaces using source-generated metadata.
    /// </summary>
    /// <param name="json">The command output.</param>
    /// <returns>The decoded entries, or null when no array was emitted.</returns>
    /// <exception cref="NetworkManagementException">The command output contains invalid JSON.</exception>
    private static List<IpLinkShowEntry>? Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(json, NetworkingJsonContext.Default.ListIpLinkShowEntry);
        }
        catch (JsonException exception)
        {
            throw new NetworkManagementException("Unable to parse 'ip' JSON output.", exception);
        }
    }
}
