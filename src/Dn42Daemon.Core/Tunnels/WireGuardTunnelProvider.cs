using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Process;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Dn42Daemon.Core.Tunnels;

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

        var (publicKey, port, fwMark, unsupported, peers, _) = await ReadConfigurationAsync(name, cancellationToken).ConfigureAwait(false);
        return new TunnelLiveState
        {
            Name = state.Name,
            Kind = state.Kind,
            Exists = state.Exists,
            Up = state.Up,
            Mtu = state.Mtu,
            Addresses = state.Addresses,
            WireGuardPublicKey = publicKey,
            WireGuardListenPort = port,
            WireGuardFwMark = fwMark,
            HasUnsupportedOptions = unsupported,
            Peers = peers
        };
    }

    /// <inheritdoc />
    protected override async Task<bool> MatchesAdoptionSettingsAsync(TunnelLinkSnapshot link, TunnelDesired desired,
        Func<string, string?> resolveSecret, CancellationToken cancellationToken)
    {
        if (desired.WireGuard is not { } settings)
        {
            return false;
        }

        var (_, port, fwMark, unsupported, peers, secretsMatch) =
            await ReadConfigurationAsync(link.Name, cancellationToken, settings, resolveSecret).ConfigureAwait(false);
        if (!secretsMatch || unsupported || port != (settings.ListenPort ?? 0) ||
            (fwMark ?? 0) != (settings.FwMark ?? 0) ||
            !PeersMatchForAdoption(peers, settings.Peers))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Compares the peers reported by <c>wg show dump</c> with the peers declared for adoption.
    /// </summary>
    /// <remarks>
    /// The endpoint is intentionally not compared. The kernel only reports a resolved address, so a
    /// peer declared by host name can never equal the live text, and a peer that roams or is reached
    /// through NAT changes its address and port at runtime. Every apply re-syncs the endpoint from the
    /// declaration, so the endpoint cannot identify a different tunnel; the public key, the allowed IP
    /// ranges and the keepalive interval identify the peer instead.
    /// </remarks>
    /// <param name="observed">The peers reported by the live interface.</param>
    /// <param name="expected">The peers declared by the project.</param>
    /// <returns>True when both sides describe the same peers.</returns>
    internal static bool PeersMatchForAdoption(
        IReadOnlyList<WireGuardPeerState> observed,
        IReadOnlyList<WireGuardPeer> expected)
    {
        if (observed.Count != expected.Count)
        {
            return false;
        }

        var expectedPeers = expected.ToDictionary(static peer => peer.PublicKey, StringComparer.Ordinal);
        foreach (var peer in observed)
        {
            if (!expectedPeers.Remove(peer.PublicKey, out var declared) ||
                peer.PersistentKeepalive != (declared.PersistentKeepalive ?? 0) ||
                !peer.AllowedIps.ToHashSet(StringComparer.Ordinal).SetEquals(declared.AllowedIps))
            {
                return false;
            }
        }

        return expectedPeers.Count == 0;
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
        var created = false;
        try
        {
            if (existing is null)
            {
                await RunIpCheckedAsync(["link", "add", "dev", desired.Name, "type", "wireguard"], cancellationToken)
                    .ConfigureAwait(false);
                created = true;
            }

            await ConfigureAsync(desired.Name, configPath, created, cancellationToken).ConfigureAwait(false);
            await ApplyAddressesAsync(desired, cancellationToken).ConfigureAwait(false);
            await ApplyLinkSettingsAsync(desired, cancellationToken).ConfigureAwait(false);

            return CreateResult(
                desired,
                created
                    ? adopted ? TunnelApplyOutcome.Recreated : TunnelApplyOutcome.Created
                    : TunnelApplyOutcome.Updated);
        }
        catch (Exception exception) when (created)
        {
            // A failed setconf (for example, DNS failure) must not leave an empty link behind.
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            try
            {
                await DeleteLinkAsync(desired.Name, cleanup.Token).ConfigureAwait(false);
            }
            catch (Exception cleanupException)
            {
                throw new AggregateException($"Could not clean up new WireGuard tunnel '{desired.Name}'.", exception, cleanupException);
            }

            throw;
        }
        finally
        {
            DeletePrivateFile(configPath);
        }
    }

    /// <summary>Configures WireGuard without propagating diagnostics that could contain key material.</summary>
    /// <param name="name">The WireGuard link to configure.</param>
    /// <param name="configPath">The private configuration file.</param>
    /// <param name="created">Whether the link was just created.</param>
    /// <param name="cancellationToken">Token that cancels configuration.</param>
    /// <returns>A task completing when WireGuard accepts the configuration.</returns>
    /// <exception cref="TunnelCommandException">WireGuard rejected the configuration or timed out.</exception>
    /// <exception cref="OperationCanceledException">Configuration was canceled.</exception>
    private async Task ConfigureAsync(string name, string configPath, bool created, CancellationToken cancellationToken)
    {
        var operation = created ? "setconf" : "syncconf";
        var result = await RunWgAsync([operation, name, configPath], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode == 0 && !result.TimedOut)
        {
            return;
        }

        var error = result.StandardError;
        var dnsFailure = error.Contains("name resolution", StringComparison.OrdinalIgnoreCase) ||
            error.Contains("Name or service not known", StringComparison.Ordinal) ||
            error.Contains("Name does not resolve", StringComparison.Ordinal) ||
            error.Contains("Try again", StringComparison.Ordinal);
        throw new TunnelCommandException(Context.WgBinary, [operation, name], new ProcessResult
        {
            ExitCode = result.ExitCode,
            TimedOut = result.TimedOut,
            StandardError = dnsFailure ? "Unable to resolve a WireGuard peer endpoint." : "WireGuard configuration failed."
        });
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

        if (settings.FwMark is { } fwMark)
        {
            builder.Append("FwMark = ")
                .Append(fwMark.ToString(CultureInfo.InvariantCulture))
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

        cancellationToken.ThrowIfCancellationRequested();
        var stream = new FileStream(path, options);
        try
        {
            await using (stream.ConfigureAwait(false))
            {
                await stream.WriteAsync(Encoding.UTF8.GetBytes(content), cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        catch
        {
            DeletePrivateFile(path);
            throw;
        }

        return path;
    }

    /// <summary>Reads public WireGuard settings and peer telemetry without returning secret values.</summary>
    /// <param name="name">The WireGuard device name.</param>
    /// <param name="cancellationToken">The token that cancels the wg query.</param>
    /// <param name="expected">The desired settings, when verifying key values for adoption.</param>
    /// <param name="resolveSecret">Resolves desired key references when verification is requested.</param>
    /// <returns>Public settings, a null port for incomplete data, and the result of any key verification.</returns>
    private async Task<(string? PublicKey, int? Port, uint? FwMark, bool Unsupported, List<WireGuardPeerState> Peers, bool SecretsMatch)>
        ReadConfigurationAsync(string name, CancellationToken cancellationToken,
            WireGuardSettings? expected = null, Func<string, string?>? resolveSecret = null)
    {
        var result = await RunWgAsync(["show", name, "dump"], cancellationToken).ConfigureAwait(false);
        if (result.TimedOut || result.ExitCode != 0 || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return (null, null, null, false, [], false);
        }

        var lines = result.StandardOutput.Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var header = lines[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var publicKey = header.Length >= 2 ? NormalizeNone(header[1]) : null;
        int? port = header.Length == 4 && !result.OutputTruncated &&
                    ushort.TryParse(header[2], NumberStyles.None, CultureInfo.InvariantCulture, out var listenPort)
            ? listenPort
            : null;
        var unsupported = false;
        uint? fwMark = null;
        if (header.Length == 4)
        {
            unsupported = !NetworkRules.TryParseWireGuardFwMark(header[3], out var mark);
            if (!unsupported && mark != 0)
            {
                fwMark = mark;
            }
        }
        var secretsMatch = expected?.PrivateKeyRef is { } privateKey && resolveSecret is not null &&
                           port is not null && MatchesKey(header[0], resolveSecret(privateKey));
        var expectedPeers = expected?.Peers.ToDictionary(static peer => peer.PublicKey, StringComparer.Ordinal);
        var peers = new List<WireGuardPeerState>();
        for (var index = 1; index < lines.Length; index++)
        {
            var fields = lines[index].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length != 8)
            {
                port = null;
                continue;
            }

            int? keepalive = fields[7] == "off"
                ? 0
                : int.TryParse(fields[7], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) ? seconds : null;
            if (keepalive is null)
            {
                port = null;
            }

            if (secretsMatch && expectedPeers is not null && resolveSecret is not null)
            {
                secretsMatch = expectedPeers.TryGetValue(fields[0], out var expectedPeer) &&
                    (expectedPeer.PresharedKeyRef is { } reference
                        ? MatchesKey(fields[1], resolveSecret(reference))
                        : NormalizeNone(fields[1]) is null);
            }

            peers.Add(new WireGuardPeerState
            {
                PublicKey = fields[0],
                HasPresharedKey = NormalizeNone(fields[1]) is not null,
                Endpoint = NormalizeNone(fields[2]),
                AllowedIps = ParseAllowedIps(fields[3]),
                LatestHandshake = FormatHandshake(fields[4]),
                TransferRx = ParseInt64(fields[5]),
                TransferTx = ParseInt64(fields[6]),
                PersistentKeepalive = keepalive
            });
        }

        return (publicKey, port, fwMark, unsupported, peers, secretsMatch);
    }

    /// <summary>Compares a kernel key with the proposed key without exposing either value.</summary>
    /// <param name="observed">The base64 key observed in the live configuration.</param>
    /// <param name="expected">The proposed base64 key from the secret resolver.</param>
    /// <returns>Whether both decode to the same WireGuard key bytes.</returns>
    private static bool MatchesKey(string observed, string? expected)
    {
        Span<byte> liveKey = stackalloc byte[32];
        Span<byte> expectedKey = stackalloc byte[32];
        try
        {
            return expected is not null &&
                   Convert.TryFromBase64String(observed, liveKey, out var liveLength) && liveLength == liveKey.Length &&
                   Convert.TryFromBase64String(expected, expectedKey, out var expectedLength) && expectedLength == expectedKey.Length &&
                   CryptographicOperations.FixedTimeEquals(liveKey, expectedKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(liveKey);
            CryptographicOperations.ZeroMemory(expectedKey);
        }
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
