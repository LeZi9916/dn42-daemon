using Dn42Daemon.Contracts.Models;
using System.Diagnostics.CodeAnalysis;

namespace Dn42Daemon.Core.Tunnels;

/// <summary>Maps <see cref="TunnelKind"/> to its provider implementation.</summary>
public sealed class TunnelRegistry
{
    /// <summary>
    /// Stores the itunnel provider.
    /// </summary>
    private readonly Dictionary<TunnelKind, ITunnelProvider> _providers;
    /// <summary>
    /// Stores the  kinds.
    /// </summary>
    private readonly TunnelKind[] _kinds;

    /// <summary>Creates a registry with the built-in providers.</summary>
    public TunnelRegistry(TunnelContext context)
        : this(CreateDefaultProviders(context))
    {
    }

    /// <summary>
    /// Initializes a new instance of the TunnelRegistry class.
    /// </summary>
    /// <param name="providers">The providers.</param>
    /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public TunnelRegistry(IEnumerable<ITunnelProvider> providers)
    {
        ArgumentNullException.ThrowIfNull(providers);

        _providers = new Dictionary<TunnelKind, ITunnelProvider>();
        foreach (var provider in providers)
        {
            ArgumentNullException.ThrowIfNull(provider);
            if (!_providers.TryAdd(provider.Kind, provider))
            {
                throw new ArgumentException(
                    $"A tunnel provider for kind '{provider.Kind}' is already registered.",
                    nameof(providers));
            }
        }

        var missing = new List<TunnelKind>();
        foreach (var kind in Enum.GetValues<TunnelKind>())
        {
            if (!_providers.ContainsKey(kind))
            {
                missing.Add(kind);
            }
        }

        if (missing.Count > 0)
        {
            throw new ArgumentException(
                $"No tunnel provider is registered for: {string.Join(", ", missing)}.",
                nameof(providers));
        }

        _kinds = [.. _providers.Keys.OrderBy(static kind => (int)kind)];
    }

    /// <summary>
    /// Gets the kinds.
    /// </summary>
    public IReadOnlyList<TunnelKind> Kinds => _kinds;

    /// <summary>
    /// Gets the tunnel registry.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public ITunnelProvider Get(TunnelKind kind)
    {
        if (_providers.TryGetValue(kind, out var provider))
        {
            return provider;
        }

        throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported tunnel kind.");
    }

    /// <summary>
    /// Attempts to get.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="provider">When this method returns, contains the provider for the requested kind, or <see langword="null"/> when no provider is registered.</param>
    /// <returns>true when the operation succeeds; otherwise, false.</returns>
    public bool TryGet(TunnelKind kind, [NotNullWhen(true)] out ITunnelProvider? provider)
    {
        return _providers.TryGetValue(kind, out provider);
    }

    /// <summary>Resolves the tunnel protocol from a kernel link kind.</summary>
    /// <param name="linkKind">The link kind reported by iproute2.</param>
    /// <returns>The supported tunnel protocol, or null for other links.</returns>
    public static TunnelKind? ResolveLinkKind(string? linkKind)
    {
        return linkKind switch
        {
            "wireguard" => TunnelKind.WireGuard,
            "gre" => TunnelKind.Gre,
            "ipip" => TunnelKind.IpIp,
            _ => null
        };
    }

    /// <summary>
    /// Creates the default providers.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <returns>The result of the operation.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    private static ITunnelProvider[] CreateDefaultProviders(TunnelContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return
        [
            new WireGuardTunnelProvider(context),
            new GreTunnelProvider(context),
            new IpIpTunnelProvider(context)
        ];
    }
}
