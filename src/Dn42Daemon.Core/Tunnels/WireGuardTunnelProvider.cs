using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Core.Tunnels
{
    /// <summary>
    /// WireGuard tunnel provider. The private key and preshared keys are written to a private temporary
    /// configuration file (mode 0600 on Unix) that is passed to <c>wg setconf</c> or <c>wg syncconf</c>;
    /// key material never appears in process arguments or exception messages.
    /// </summary>
    public sealed class WireGuardTunnelProvider : TunnelProviderBase
    {
        /// <summary>
        /// Initializes a new instance of the WireGuardTunnelProvider class.
        /// </summary>
        /// <param name="context">The context.</param>
        public WireGuardTunnelProvider(TunnelContext context)
            : base(context)
        {
        }

        /// <summary>
        /// Gets the kind.
        /// </summary>
        public override TunnelKind Kind => TunnelKind.WireGuard;

        /// <summary>
        /// Reads the wire guard tunnel provider.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        public override async Task<TunnelLiveState?> ReadAsync(
            string name,
            CancellationToken cancellationToken = default)
        {
            var state = await base.ReadAsync(name, cancellationToken).ConfigureAwait(false);
            if (state is null)
            {
                return null;
            }

            var peers = await ReadPeersAsync(name, cancellationToken).ConfigureAwait(false);
            return new TunnelLiveState
            {
                Name = state.Name,
                Kind = state.Kind,
                Exists = state.Exists,
                Up = state.Up,
                Mtu = state.Mtu,
                Addresses = state.Addresses,
                Peers = [.. peers]
            };
        }

        /// <summary>
        /// Applies the configuration.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="TunnelConfigurationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="TunnelConflictException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public override async Task<TunnelApplyResult> ApplyAsync(
            TunnelDesired desired,
            CancellationToken cancellationToken = default)
        {
            ValidateTunnel(desired);
            if (desired.Kind != TunnelKind.WireGuard)
            {
                throw new TunnelConfigurationException(
                    $"Tunnel '{desired.Name}' is not a {TunnelKind.WireGuard} tunnel.");
            }

            if (desired.DesiredState == DesiredPresence.Absent)
            {
                await DeleteAsync(desired.Name, cancellationToken).ConfigureAwait(false);
                return CreateResult(desired, TunnelApplyOutcome.Deleted);
            }

            var settings = desired.WireGuard ??
                           throw new TunnelConfigurationException(
                               $"WireGuard tunnel '{desired.Name}' requires WireGuard settings.");

            ValidateSettings(desired.Name, settings);

            // Resolve every secret before touching the interface so a missing secret cannot leave a
            // half-configured link behind.
            var config = BuildConfig(desired.Name, settings);

            var existing = await ReadLinkAsync(desired.Name, cancellationToken).ConfigureAwait(false);
            var adopted = false;
            if (existing is not null && existing.Kind != TunnelKind.WireGuard)
            {
                if (!desired.AdoptExisting)
                {
                    throw new TunnelConflictException(desired.Name, TunnelKind.WireGuard, existing.Kind);
                }

                await RunIpCheckedAsync(["link", "del", "dev", desired.Name], cancellationToken)
                    .ConfigureAwait(false);
                existing = null;
                adopted = true;
            }

            var configPath = await WritePrivateConfigAsync(config, cancellationToken).ConfigureAwait(false);
            try
            {
                var created = existing is null;
                if (created)
                {
                    await RunIpCheckedAsync(["link", "add", "dev", desired.Name, "type", "wireguard"], cancellationToken)
                        .ConfigureAwait(false);
                    await RunWgCheckedAsync(["setconf", desired.Name, configPath], cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await RunWgCheckedAsync(["syncconf", desired.Name, configPath], cancellationToken)
                        .ConfigureAwait(false);
                }

                await ApplyAddressesAsync(desired, cancellationToken).ConfigureAwait(false);
                await ApplyLinkSettingsAsync(desired, cancellationToken).ConfigureAwait(false);

                return CreateResult(
                    desired,
                    created
                        ? adopted ? TunnelApplyOutcome.Recreated : TunnelApplyOutcome.Created
                        : TunnelApplyOutcome.Updated);
            }
            finally
            {
                DeletePrivateFile(configPath);
            }
        }

        /// <summary>
        /// Validates the settings.
        /// </summary>
        /// <param name="tunnelName">The tunnel name.</param>
        /// <param name="settings">The settings.</param>
        /// <exception cref="TunnelConfigurationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private static void ValidateSettings(string tunnelName, WireGuardSettings settings)
        {
            if (!NetworkRules.IsValidPort(settings.ListenPort))
            {
                throw new TunnelConfigurationException(
                    string.Concat(
                        "WireGuard tunnel '",
                        tunnelName,
                        "' has an invalid listen port ",
                        settings.ListenPort?.ToString(CultureInfo.InvariantCulture) ?? "<null>",
                        "."));
            }

            if (settings.PrivateKeyRef is { Length: > 0 } privateKeyRef && !PathRules.IsValidBlockId(privateKeyRef))
            {
                throw new TunnelConfigurationException(
                    $"WireGuard tunnel '{tunnelName}' has an invalid private key reference '{privateKeyRef}'.");
            }

            var seenPeers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var peer in settings.Peers ?? [])
            {
                if (!NetworkRules.IsValidWireGuardKey(peer.PublicKey))
                {
                    throw new TunnelConfigurationException(
                        $"WireGuard tunnel '{tunnelName}' has an invalid peer public key.");
                }

                if (!seenPeers.Add(peer.PublicKey))
                {
                    throw new TunnelConfigurationException(
                        $"WireGuard tunnel '{tunnelName}' declares duplicate peer '{peer.PublicKey}'.");
                }

                if (peer.PresharedKeyRef is { Length: > 0 } presharedKeyRef &&
                    !PathRules.IsValidBlockId(presharedKeyRef))
                {
                    throw new TunnelConfigurationException(
                        $"WireGuard tunnel '{tunnelName}' has an invalid preshared key reference '{presharedKeyRef}'.");
                }

                if (peer.Endpoint is { Length: > 0 } endpoint &&
                    !NetworkRules.TryParseEndpoint(endpoint, out _, out _))
                {
                    throw new TunnelConfigurationException(
                        $"WireGuard tunnel '{tunnelName}' has an invalid peer endpoint '{endpoint}'.");
                }

                if (peer.PersistentKeepalive is { } keepalive && keepalive is < 0 or > 65535)
                {
                    throw new TunnelConfigurationException(
                        string.Concat(
                            "WireGuard tunnel '",
                            tunnelName,
                            "' has an invalid persistent keepalive ",
                            keepalive.ToString(CultureInfo.InvariantCulture),
                            "."));
                }

                foreach (var allowedIp in peer.AllowedIps ?? [])
                {
                    if (!NetworkRules.TryParseCidr(allowedIp, out _))
                    {
                        throw new TunnelConfigurationException(
                            $"WireGuard tunnel '{tunnelName}' has an invalid allowed IP '{allowedIp}'.");
                    }
                }
            }
        }

        /// <summary>
        /// Builds the config.
        /// </summary>
        /// <param name="tunnelName">The tunnel name.</param>
        /// <param name="settings">The settings.</param>
        /// <returns>The resulting string.</returns>
        private string BuildConfig(string tunnelName, WireGuardSettings settings)
        {
            var builder = new StringBuilder();
            builder.Append("[Interface]\n");

            if (settings.PrivateKeyRef is { Length: > 0 } privateKeyRef)
            {
                builder.Append("PrivateKey = ")
                    .Append(ResolveSecret(privateKeyRef, tunnelName, "private key"))
                    .Append('\n');
            }

            if (settings.ListenPort is { } listenPort)
            {
                builder.Append("ListenPort = ")
                    .Append(listenPort.ToString(CultureInfo.InvariantCulture))
                    .Append('\n');
            }

            foreach (var peer in (settings.Peers ?? []).OrderBy(static peer => peer.PublicKey, StringComparer.Ordinal))
            {
                builder.Append('\n');
                builder.Append("[Peer]\n");
                builder.Append("PublicKey = ").Append(peer.PublicKey).Append('\n');

                if (peer.PresharedKeyRef is { Length: > 0 } presharedKeyRef)
                {
                    builder.Append("PresharedKey = ")
                        .Append(ResolveSecret(presharedKeyRef, tunnelName, "preshared key"))
                        .Append('\n');
                }

                if (!string.IsNullOrWhiteSpace(peer.Endpoint))
                {
                    builder.Append("Endpoint = ").Append(peer.Endpoint).Append('\n');
                }

                if (peer.AllowedIps is { Count: > 0 } allowedIps)
                {
                    var ordered = allowedIps.OrderBy(static value => value, StringComparer.Ordinal);
                    builder.Append("AllowedIPs = ").Append(string.Join(", ", ordered)).Append('\n');
                }

                if (peer.PersistentKeepalive is { } keepalive)
                {
                    builder.Append("PersistentKeepalive = ")
                        .Append(keepalive.ToString(CultureInfo.InvariantCulture))
                        .Append('\n');
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// Resolves the secret.
        /// </summary>
        /// <param name="reference">The reference.</param>
        /// <param name="tunnelName">The tunnel name.</param>
        /// <param name="role">The role.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="TunnelConfigurationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private string ResolveSecret(string reference, string tunnelName, string role)
        {
            var value = Context.SecretResolver(reference);
            if (string.IsNullOrEmpty(value))
            {
                throw new TunnelConfigurationException(
                    $"Secret '{reference}' for the {role} of tunnel '{tunnelName}' is not available.");
            }

            if (value.IndexOfAny(['\r', '\n']) >= 0)
            {
                throw new TunnelConfigurationException(
                    $"Secret '{reference}' for tunnel '{tunnelName}' contains invalid characters.");
            }

            return value;
        }

        /// <summary>
        /// Writes the private config.
        /// </summary>
        /// <param name="content">The content.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="TunnelConfigurationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private async Task<string> WritePrivateConfigAsync(string content, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(Context.RuntimeDirectory))
            {
                throw new TunnelConfigurationException(
                    "A runtime directory is required to configure WireGuard interfaces.");
            }

            Directory.CreateDirectory(Context.RuntimeDirectory);
            var path = Path.Combine(
                Context.RuntimeDirectory,
                string.Concat("wg-", Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture), ".conf"));

            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
                Options = FileOptions.None
            };

            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            var payload = Encoding.UTF8.GetBytes(content);
            await using (var stream = new FileStream(path, options))
            {
                await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return path;
        }

        /// <summary>
        /// Reads the peers.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        private async Task<IReadOnlyList<WireGuardPeerState>> ReadPeersAsync(
            string name,
            CancellationToken cancellationToken)
        {
            var result = await RunWgAsync(["show", name, "dump"], cancellationToken).ConfigureAwait(false);
            if (result.TimedOut || result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
            {
                return [];
            }

            var peers = new List<WireGuardPeerState>();
            var lines = result.StandardOutput.Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            // The first line describes the interface itself; peers follow as tab-separated fields.
            for (var index = 1; index < lines.Length; index++)
            {
                var fields = lines[index].Split('\t');
                if (fields.Length < 8)
                {
                    fields = lines[index].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                }

                if (fields.Length < 8)
                {
                    continue;
                }

                peers.Add(new WireGuardPeerState
                {
                    PublicKey = fields[0],
                    Endpoint = NormalizeNone(fields[2]),
                    AllowedIps = ParseAllowedIps(fields[3]),
                    LatestHandshake = FormatHandshake(fields[4]),
                    TransferRx = ParseInt64(fields[5]),
                    TransferTx = ParseInt64(fields[6])
                });
            }

            return peers;
        }

        /// <summary>
        /// Parses the allowed ips.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting collection.</returns>
        private static List<string> ParseAllowedIps(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value, "(none)", StringComparison.Ordinal))
            {
                return [];
            }

            return [.. value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        }

        /// <summary>
        /// Normalizes the none.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The result of the operation.</returns>
        private static string? NormalizeNone(string value)
        {
            return string.IsNullOrWhiteSpace(value) || string.Equals(value, "(none)", StringComparison.Ordinal)
                ? null
                : value;
        }

        /// <summary>
        /// Formats the handshake.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting string.</returns>
        private static string FormatHandshake(string value)
        {
            if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0)
            {
                return "never";
            }

            return DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Parses the int64.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting numeric value.</returns>
        private static long ParseInt64(string value)
        {
            return long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) ? result : 0;
        }

        /// <summary>
        /// Deletes the private file.
        /// </summary>
        /// <param name="path">The path.</param>
        private static void DeletePrivateFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
