using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Process;
using System.Globalization;
using System.Text.Json;

namespace Dn42Daemon.Core.Tunnels
{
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
                Addresses = [.. addresses]
            };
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
            if (result.TimedOut || result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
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

                    return new TunnelLinkSnapshot
                    {
                        Name = GetString(element, "ifname") ?? name,
                        Kind = ParseKind(GetNestedString(element, "linkinfo", "info_kind")),
                        Mtu = GetNullableInt32(element, "mtu"),
                        Up = HasFlag(element, "UP")
                    };
                }

                return null;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        /// <summary>
        /// Reads the addresses.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        protected async Task<IReadOnlyList<string>> ReadAddressesAsync(
            string name,
            CancellationToken cancellationToken)
        {
            var result = await RunIpAsync(["-j", "addr", "show", "dev", name], cancellationToken).ConfigureAwait(false);
            if (result.TimedOut || result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
            {
                return [];
            }

            var addresses = new List<string>();
            try
            {
                using var document = JsonDocument.Parse(result.StandardOutput, s_jsonOptions);
                if (document.RootElement.ValueKind != JsonValueKind.Array)
                {
                    return [];
                }

                foreach (var element in document.RootElement.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object ||
                        !element.TryGetProperty("addr_info", out var addressInfo) ||
                        addressInfo.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    foreach (var info in addressInfo.EnumerateArray())
                    {
                        if (info.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        var family = GetString(info, "family");
                        if (!string.Equals(family, "inet", StringComparison.Ordinal) &&
                            !string.Equals(family, "inet6", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var local = GetString(info, "local");
                        if (string.IsNullOrWhiteSpace(local))
                        {
                            continue;
                        }

                        var scope = GetString(info, "scope");
                        if (string.Equals(scope, "link", StringComparison.Ordinal) ||
                            string.Equals(scope, "host", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        var prefix = GetNullableInt32(info, "prefixlen");
                        addresses.Add(prefix is { } length
                            ? string.Concat(local, "/", length.ToString(CultureInfo.InvariantCulture))
                            : local);
                    }
                }
            }
            catch (JsonException)
            {
                return [];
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

        /// <summary>
        /// Parses the kind.
        /// </summary>
        /// <param name="infoKind">The info kind.</param>
        /// <returns>The result of the operation.</returns>
        private static TunnelKind? ParseKind(string? infoKind)
        {
            return infoKind switch
            {
                "wireguard" => TunnelKind.WireGuard,
                "gre" => TunnelKind.Gre,
                "ipip" => TunnelKind.IpIp,
                _ => null
            };
        }

        /// <summary>
        /// Gets the string.
        /// </summary>
        /// <param name="element">The element.</param>
        /// <param name="propertyName">The property name.</param>
        /// <returns>The result of the operation.</returns>
        private static string? GetString(JsonElement element, string propertyName)
        {
            return element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }

        /// <summary>
        /// Gets the nested string.
        /// </summary>
        /// <param name="element">The element.</param>
        /// <param name="objectName">The object name.</param>
        /// <param name="propertyName">The property name.</param>
        /// <returns>The result of the operation.</returns>
        private static string? GetNestedString(JsonElement element, string objectName, string propertyName)
        {
            if (!element.TryGetProperty(objectName, out var nested) || nested.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return GetString(nested, propertyName);
        }

        /// <summary>
        /// Gets the nullable int32.
        /// </summary>
        /// <param name="element">The element.</param>
        /// <param name="propertyName">The property name.</param>
        /// <returns>The result of the operation.</returns>
        private static int? GetNullableInt32(JsonElement element, string propertyName)
        {
            return element.TryGetProperty(propertyName, out var value) &&
                   value.ValueKind == JsonValueKind.Number &&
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
        }
    }
}
