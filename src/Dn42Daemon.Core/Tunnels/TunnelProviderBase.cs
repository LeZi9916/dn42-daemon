using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Networking;
using Dn42Daemon.Core.Process;
using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace Dn42Daemon.Core.Tunnels;

/// <summary>
/// Shared command plumbing for tunnel providers. Every command runs through
/// <see cref="TunnelContext.ProcessRunner"/> so the providers stay testable and AOT-safe.
/// </summary>
public abstract class TunnelProviderBase : ITunnelProvider
{
    /// <summary>
    /// Contains the shared s json options value.
    /// </summary>
    private static readonly JsonDocumentOptions s_jsonOptions = new()
    {
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = 32
    };

    /// <summary>Lists tunnel flags the project format cannot express.</summary>
    private static readonly string[] s_unsupportedFlags =
        ["external", "ignore_df", "iseq", "oseq", "icsum", "ocsum"];

    /// <summary>
    /// Initializes a new instance of the TunnelProviderBase class.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    protected TunnelProviderBase(TunnelContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Context = context;
    }

    /// <summary>
    /// Gets the context.
    /// </summary>
    protected TunnelContext Context { get; }

    /// <summary>
    /// Gets the kind.
    /// </summary>
    public abstract TunnelKind Kind { get; }

    /// <summary>
    /// Applies the configuration.
    /// </summary>
    /// <param name="desired">The desired.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
    public abstract Task<TunnelApplyResult> ApplyAsync(
        TunnelDesired desired,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads the tunnel provider base.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
    public virtual async Task<TunnelLiveState?> ReadAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        ValidateName(name);
        var link = await ReadLinkAsync(name, cancellationToken).ConfigureAwait(false);
        if (link is null)
        {
            return null;
        }

        var addresses = await ReadAddressesAsync(name, cancellationToken).ConfigureAwait(false);
        return new TunnelLiveState
        {
            Name = link.Name,
            Kind = link.Kind ?? Kind,
            Exists = true,
            Up = link.Up,
            Mtu = link.Mtu,
            Addresses = [.. addresses],
            LocalEndpoint = link.LocalEndpoint,
            RemoteEndpoint = link.RemoteEndpoint,
            Ttl = link.Ttl,
            UnderlayInterface = link.UnderlayInterface,
            GreKey = link.GreKey,
            HasUnsupportedOptions = link.HasUnsupportedOptions
        };
    }

    /// <inheritdoc />
    public async Task<bool> MatchesForAdoptionAsync(TunnelDesired desired, Func<string, string?> resolveSecret,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(desired);
        ArgumentNullException.ThrowIfNull(resolveSecret);
        ValidateName(desired.Name);
        if (desired.DesiredState is not (DesiredPresence.Up or DesiredPresence.Down))
        {
            return false;
        }

        var link = await ReadLinkAsync(desired.Name, cancellationToken).ConfigureAwait(false);
        if (link is null || link.Name != desired.Name || link.Kind != desired.Kind ||
            link.Up != (desired.DesiredState == DesiredPresence.Up) || link.Mtu != desired.Mtu ||
            link.HasUnsupportedOptions || link.UnderlayInterface != desired.UnderlayInterface)
        {
            return false;
        }

        var addresses = await TryReadAddressesAsync(desired.Name, cancellationToken).ConfigureAwait(false);
        if (addresses is null ||
            !addresses.Select(CidrValues.Normalize).ToHashSet(StringComparer.Ordinal)
                .SetEquals(desired.Addresses.Select(CidrValues.Normalize)))
        {
            return false;
        }

        return await MatchesAdoptionSettingsAsync(link, desired, resolveSecret, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Verifies protocol-specific settings before a tunnel can be adopted without a live write.</summary>
    /// <param name="link">The observed link and its kernel options.</param>
    /// <param name="desired">The desired tunnel declaration.</param>
    /// <param name="resolveSecret">Resolves proposed WireGuard key values for WireGuard providers.</param>
    /// <param name="cancellationToken">Cancels protocol-specific reads.</param>
    /// <returns>Whether the protocol options match the live link.</returns>
    protected virtual Task<bool> MatchesAdoptionSettingsAsync(TunnelLinkSnapshot link, TunnelDesired desired,
        Func<string, string?> resolveSecret, CancellationToken cancellationToken)
    {
        var (local, remote, ttl, key) = desired.Kind switch
        {
            TunnelKind.Gre when desired.Gre is { } gre => (gre.Local, gre.Remote, gre.Ttl, gre.Key),
            TunnelKind.IpIp when desired.IpIp is { } ipip => (ipip.Local, ipip.Remote, ipip.Ttl, (uint?)null),
            _ => ((string?)null, (string?)null, (int?)null, (uint?)null)
        };
        return Task.FromResult(
            NetworkRules.TryParseAddress(link.LocalEndpoint, out var liveLocal) &&
            NetworkRules.TryParseAddress(local, out var desiredLocal) && liveLocal.Equals(desiredLocal) &&
            NetworkRules.TryParseAddress(link.RemoteEndpoint, out var liveRemote) &&
            NetworkRules.TryParseAddress(remote, out var desiredRemote) && liveRemote.Equals(desiredRemote) &&
            link.Ttl == ttl && link.GreKey == key);
    }

    /// <summary>
    /// Deletes the tunnel provider base.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="TunnelConflictException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public virtual async Task DeleteAsync(string name, CancellationToken cancellationToken = default)
    {
        ValidateName(name);
        var existing = await ReadLinkAsync(name, cancellationToken).ConfigureAwait(false);
        if (existing is null)
        {
            return;
        }

        if (existing.Kind != Kind)
        {
            throw new TunnelConflictException(name, Kind, existing.Kind);
        }

        await DeleteLinkAsync(name, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates the name.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <exception cref="TunnelConfigurationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    protected static void ValidateName(string name)
    {
        if (!PathRules.IsValidInterfaceName(name))
        {
            throw new TunnelConfigurationException($"Invalid tunnel interface name '{name}'.");
        }
    }

    /// <summary>
    /// Validates the tunnel.
    /// </summary>
    /// <param name="desired">The desired.</param>
    /// <exception cref="TunnelConfigurationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    protected static void ValidateTunnel(TunnelDesired desired)
    {
        ArgumentNullException.ThrowIfNull(desired);
        ValidateName(desired.Name);

        if (!NetworkRules.IsValidMtu(desired.Mtu))
        {
            throw new TunnelConfigurationException(
                string.Concat(
                    "Tunnel '",
                    desired.Name,
                    "' has an invalid MTU ",
                    desired.Mtu?.ToString(CultureInfo.InvariantCulture) ?? "<null>",
                    "."));
        }

        foreach (var address in desired.Addresses ?? [])
        {
            if (!NetworkRules.TryParseCidr(address, out _))
            {
                throw new TunnelConfigurationException(
                    $"Tunnel '{desired.Name}' has an invalid address '{address}'.");
            }
        }

        if (desired.UnderlayInterface is { } underlay && !PathRules.IsValidInterfaceName(underlay))
        {
            throw new TunnelConfigurationException(
                $"Tunnel '{desired.Name}' has an invalid underlay interface '{underlay}'.");
        }
    }

    /// <summary>
    /// Creates the result.
    /// </summary>
    /// <param name="desired">The desired.</param>
    /// <param name="outcome">The outcome.</param>
    /// <returns>The result of the operation.</returns>
    protected TunnelApplyResult CreateResult(TunnelDesired desired, TunnelApplyOutcome outcome)
    {
        return new TunnelApplyResult
        {
            Name = desired.Name,
            Kind = Kind,
            Outcome = outcome,
            AppliedAt = Context.TimeProvider.GetUtcNow(),
            Addresses = desired.Addresses ?? []
        };
    }

    /// <summary>
    /// Runs the ip.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
    protected Task<ProcessResult> RunIpAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        return Context.ProcessRunner.RunAsync(
            Context.IpBinary,
            arguments,
            Context.CommandTimeout,
            null,
            cancellationToken);
    }

    /// <summary>
    /// Runs the wg.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
    protected Task<ProcessResult> RunWgAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        return Context.ProcessRunner.RunAsync(
            Context.WgBinary,
            arguments,
            Context.CommandTimeout,
            null,
            cancellationToken);
    }

    /// <summary>
    /// Runs the ip checked.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
    protected Task<ProcessResult> RunIpCheckedAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        return RunCheckedAsync(Context.IpBinary, arguments, cancellationToken);
    }

    /// <summary>
    /// Runs the wg checked.
    /// </summary>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
    protected Task<ProcessResult> RunWgCheckedAsync(
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        return RunCheckedAsync(Context.WgBinary, arguments, cancellationToken);
    }

    /// <summary>
    /// Builds the ip arguments.
    /// </summary>
    /// <param name="verb">The verb.</param>
    /// <param name="name">The name.</param>
    /// <param name="options">The options.</param>
    /// <returns>The resulting collection.</returns>
    protected static IReadOnlyList<string> BuildIpArguments(
        string verb,
        string name,
        IReadOnlyList<string> options)
    {
        var arguments = new List<string>(options.Count + 3) { "tunnel", verb, name };
        arguments.AddRange(options);
        return arguments;
    }

    /// <summary>
    /// Gets the delete arguments.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>The resulting collection.</returns>
    protected virtual IReadOnlyList<string> GetDeleteArguments(string name)
    {
        return ["link", "del", "dev", name];
    }

    /// <summary>
    /// Deletes the link.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="TunnelCommandException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    protected async Task DeleteLinkAsync(string name, CancellationToken cancellationToken)
    {
        var arguments = GetDeleteArguments(name);
        var result = await RunIpAsync(arguments, cancellationToken).ConfigureAwait(false);
        if (result.TimedOut)
        {
            throw new TunnelCommandException(Context.IpBinary, arguments, result);
        }

        if (result.ExitCode == 0)
        {
            return;
        }

        var fallbackArguments = new List<string> { "link", "del", "dev", name };
        var fallback = await RunIpAsync(fallbackArguments, cancellationToken).ConfigureAwait(false);
        if (fallback.TimedOut || fallback.ExitCode != 0)
        {
            throw new TunnelCommandException(Context.IpBinary, arguments, result);
        }
    }

    /// <summary>
    /// Applies the addresses.
    /// </summary>
    /// <param name="desired">The desired.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    protected async Task ApplyAddressesAsync(TunnelDesired desired, CancellationToken cancellationToken)
    {
        foreach (var address in desired.Addresses ?? [])
        {
            var arguments = new List<string> { "addr", "replace", address, "dev", desired.Name };
            await RunIpCheckedAsync(arguments, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Applies the link settings.
    /// </summary>
    /// <param name="desired">The desired.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    protected async Task ApplyLinkSettingsAsync(TunnelDesired desired, CancellationToken cancellationToken)
    {
        if (desired.Mtu is { } mtu)
        {
            var mtuArguments = new List<string>
            {
                "link",
                "set",
                "dev",
                desired.Name,
                "mtu",
                mtu.ToString(CultureInfo.InvariantCulture)
            };
            await RunIpCheckedAsync(mtuArguments, cancellationToken).ConfigureAwait(false);
        }

        if (desired.DesiredState == DesiredPresence.Up)
        {
            await RunIpCheckedAsync(["link", "set", "dev", desired.Name, "up"], cancellationToken)
                .ConfigureAwait(false);
        }
        else if (desired.DesiredState == DesiredPresence.Down)
        {
            await RunIpCheckedAsync(["link", "set", "dev", desired.Name, "down"], cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads the link.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
    protected async Task<TunnelLinkSnapshot?> ReadLinkAsync(string name, CancellationToken cancellationToken)
    {
        var result = await RunIpAsync(["-j", "-d", "link", "show", "dev", name], cancellationToken).ConfigureAwait(false);
        if (result.TimedOut || result.OutputTruncated || result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(result.StandardOutput, s_jsonOptions);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                return ParseLink(element, name);
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads the addresses available for a live tunnel summary.</summary>
    /// <param name="name">The tunnel name.</param>
    /// <param name="cancellationToken">The token that cancels the address query.</param>
    /// <returns>The observed addresses, or an empty list when unavailable.</returns>
    /// <exception cref="OperationCanceledException">The address query was canceled.</exception>
    protected async Task<IReadOnlyList<string>> ReadAddressesAsync(string name, CancellationToken cancellationToken)
    {
        return await TryReadAddressesAsync(name, cancellationToken).ConfigureAwait(false) ?? [];
    }

    /// <summary>Reads and validates the address snapshot of a single tunnel.</summary>
    /// <param name="name">The tunnel name.</param>
    /// <param name="cancellationToken">The token that cancels the address query.</param>
    /// <returns>The observed addresses, or null when the command or address snapshot is incomplete.</returns>
    /// <exception cref="OperationCanceledException">The address query was canceled.</exception>
    private async Task<List<string>?> TryReadAddressesAsync(
        string name,
        CancellationToken cancellationToken)
    {
        var result = await RunIpAsync(["-j", "addr", "show", "dev", name], cancellationToken).ConfigureAwait(false);
        if (result.TimedOut || result.OutputTruncated || result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return null;
        }

        var addresses = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(result.StandardOutput, s_jsonOptions);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() != 1)
            {
                return null;
            }

            var element = root[0];
            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty("addr_info", out var addressInfo) || addressInfo.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            foreach (var info in addressInfo.EnumerateArray())
            {
                var family = GetString(info, "family");
                var scope = GetString(info, "scope");
                if (family is not ("inet" or "inet6") || scope is "link" or "host")
                {
                    continue;
                }

                var local = GetString(info, "local");
                var prefix = GetNullableInt32(info, "prefixlen");
                if (!NetworkRules.TryParseAddress(local, out var address) ||
                    prefix is not { } length || length < 0 || length > (family == "inet" ? 32 : 128))
                {
                    return null;
                }

                addresses.Add(CidrValues.Format(address, length));
            }
        }
        catch (JsonException)
        {
            return null;
        }

        addresses.Sort(StringComparer.Ordinal);
        return addresses;
    }

    /// <summary>
    /// Runs the checked.
    /// </summary>
    /// <param name="fileName">The file name.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
    /// <exception cref="TunnelCommandException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private async Task<ProcessResult> RunCheckedAsync(
        string fileName,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        var result = await Context.ProcessRunner.RunAsync(
            fileName,
            arguments,
            Context.CommandTimeout,
            null,
            cancellationToken).ConfigureAwait(false);

        if (result.TimedOut || result.ExitCode != 0)
        {
            throw new TunnelCommandException(fileName, arguments, result);
        }

        return result;
    }

    /// <summary>Reads the link and the GRE or IPIP options representable in a project.</summary>
    /// <param name="element">The JSON object describing one kernel link.</param>
    /// <param name="name">The queried device name used as a fallback.</param>
    /// <returns>The parsed link and any supported tunnel settings.</returns>
    private static TunnelLinkSnapshot ParseLink(JsonElement element, string name)
    {
        var info = GetObject(element, "linkinfo");
        var kind = TunnelRegistry.ResolveLinkKind(GetString(info, "info_kind"));
        var data = GetObject(info, "info_data");
        var inputKey = GetGreKey(data, "ikey");
        var outputKey = GetGreKey(data, "okey");
        var ttl = GetNullableInt32(data, "ttl");
        var protocol = GetString(data, "proto");
        var unsupported = data.ValueKind == JsonValueKind.Object &&
            (inputKey != outputKey ||
             ((data.TryGetProperty("ikey", out _) || data.TryGetProperty("okey", out _)) && inputKey is null) ||
             (kind == TunnelKind.IpIp && protocol is not (null or "ipip")) ||
             (data.TryGetProperty("encap", out var encapsulation) &&
              encapsulation.ValueKind != JsonValueKind.Null && GetString(data, "encap") != "none") ||
             data.TryGetProperty("tos", out _) || data.TryGetProperty("fwmark", out _) ||
             (data.TryGetProperty("pmtudisc", out var pmtu) && pmtu.ValueKind == JsonValueKind.False) ||
             s_unsupportedFlags.Any(
                 key => data.TryGetProperty(key, out var flag) && flag.ValueKind == JsonValueKind.True));
        return new TunnelLinkSnapshot
        {
            Name = GetString(element, "ifname") ?? name,
            Kind = kind,
            Mtu = GetNullableInt32(element, "mtu"),
            Up = HasFlag(element, "UP"),
            LocalEndpoint = GetString(data, "local"),
            RemoteEndpoint = GetString(data, "remote"),
            Ttl = ttl is > 0 ? ttl : null,
            UnderlayInterface = GetString(data, "link"),
            GreKey = inputKey == outputKey ? inputKey : null,
            HasUnsupportedOptions = unsupported
        };
    }

    /// <summary>Reads a GRE key encoded as an IPv4 address by iproute2.</summary>
    /// <param name="element">The tunnel options object.</param>
    /// <param name="propertyName">The input or output key property.</param>
    /// <returns>The numeric key or null when unavailable.</returns>
    private static uint? GetGreKey(JsonElement element, string propertyName)
    {
        return IPAddress.TryParse(GetString(element, propertyName), out var address) &&
               address.AddressFamily == AddressFamily.InterNetwork
            ? BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes())
            : null;
    }

    /// <summary>
    /// Gets the string.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="propertyName">The property name.</param>
    /// <returns>The result of the operation.</returns>
    private static string? GetString(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    /// <summary>Gets a nested JSON object.</summary>
    /// <param name="element">The parent JSON element.</param>
    /// <param name="propertyName">The child property name.</param>
    /// <returns>The object or an undefined element when unavailable.</returns>
    private static JsonElement GetObject(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Object
            ? value
            : default;
    }

    /// <summary>
    /// Gets the nullable int32.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="propertyName">The property name.</param>
    /// <returns>The result of the operation.</returns>
    private static int? GetNullableInt32(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object &&
               element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt32(out var result)
            ? result
            : null;
    }

    /// <summary>
    /// Determines whether flag is present.
    /// </summary>
    /// <param name="element">The element.</param>
    /// <param name="flag">The flag.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    private static bool HasFlag(JsonElement element, string flag)
    {
        if (!element.TryGetProperty("flags", out var flags) || flags.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        foreach (var entry in flags.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String &&
                string.Equals(entry.GetString(), flag, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Represents the Tunnel link snapshot.
    /// </summary>
    protected sealed class TunnelLinkSnapshot
    {
        /// <summary>
        /// Gets or initializes the name.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or initializes the kind.
        /// </summary>
        public TunnelKind? Kind { get; init; }

        /// <summary>
        /// Gets or initializes the up.
        /// </summary>
        public bool Up { get; init; }

        /// <summary>
        /// Gets or initializes the mtu.
        /// </summary>
        public int? Mtu { get; init; }

        /// <summary>Gets the local IP tunnel endpoint.</summary>
        public string? LocalEndpoint { get; init; }

        /// <summary>Gets the remote IP tunnel endpoint.</summary>
        public string? RemoteEndpoint { get; init; }

        /// <summary>Gets the configured IP tunnel TTL.</summary>
        public int? Ttl { get; init; }

        /// <summary>Gets the tunnel underlay interface.</summary>
        public string? UnderlayInterface { get; init; }

        /// <summary>Gets the shared numeric GRE key.</summary>
        public uint? GreKey { get; init; }

        /// <summary>Gets whether any options are unsupported by project declarations.</summary>
        public bool HasUnsupportedOptions { get; init; }
    }
}
