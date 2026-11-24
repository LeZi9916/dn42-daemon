using Dn42Daemon.Contracts.Models;
using System.Diagnostics.CodeAnalysis;

namespace Dn42Daemon.Core.Tunnels
{
    /// <summary>Maps <see cref="TunnelKind"/> to its provider implementation.</summary>
    public sealed class TunnelRegistry
    {
        private readonly Dictionary<TunnelKind, ITunnelProvider> _providers;
        private readonly TunnelKind[] _kinds;

        /// <summary>Creates a registry with the built-in providers.</summary>
        public TunnelRegistry(TunnelContext context)
            : this(CreateDefaultProviders(context))
        {
        }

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

        public IReadOnlyList<TunnelKind> Kinds => _kinds;

        public ITunnelProvider Get(TunnelKind kind)
        {
            if (_providers.TryGetValue(kind, out var provider))
            {
                return provider;
            }

            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported tunnel kind.");
        }

        public bool TryGet(TunnelKind kind, [NotNullWhen(true)] out ITunnelProvider? provider)
        {
            return _providers.TryGetValue(kind, out provider);
        }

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
}
