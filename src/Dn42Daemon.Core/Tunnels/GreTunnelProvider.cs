using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Globalization;

namespace Dn42Daemon.Core.Tunnels
{
    /// <summary>GRE tunnel provider backed by <c>ip tunnel</c>.</summary>
    public sealed class GreTunnelProvider : IpTunnelProviderBase
    {
        /// <summary>
        /// Initializes a new instance of the GreTunnelProvider class.
        /// </summary>
        /// <param name="context">The context.</param>
        public GreTunnelProvider(TunnelContext context)
            : base(context)
        {
        }

        /// <summary>
        /// Gets the kind.
        /// </summary>
        public override TunnelKind Kind => TunnelKind.Gre;

        /// <summary>
        /// Builds the tunnel options.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <returns>The resulting collection.</returns>
        /// <exception cref="TunnelConfigurationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        protected override IReadOnlyList<string> BuildTunnelOptions(TunnelDesired desired)
        {
            var settings = desired.Gre ??
                           throw new TunnelConfigurationException(
                               $"GRE tunnel '{desired.Name}' requires GRE settings.");

            ValidateEndpointAddress(desired.Name, settings.Local, "local");
            ValidateEndpointAddress(desired.Name, settings.Remote, "remote");

            if (!NetworkRules.IsValidTtl(settings.Ttl))
            {
                throw new TunnelConfigurationException(
                    string.Concat(
                        "GRE tunnel '",
                        desired.Name,
                        "' has an invalid TTL ",
                        settings.Ttl?.ToString(CultureInfo.InvariantCulture) ?? "<null>",
                        "."));
            }

            var options = new List<string>
            {
                "mode",
                "gre",
                "local",
                settings.Local,
                "remote",
                settings.Remote
            };

            if (settings.Ttl is { } ttl)
            {
                options.Add("ttl");
                options.Add(ttl.ToString(CultureInfo.InvariantCulture));
            }

            if (settings.Key is { } key)
            {
                options.Add("key");
                options.Add(key.ToString(CultureInfo.InvariantCulture));
            }

            if (desired.UnderlayInterface is { } underlay)
            {
                options.Add("dev");
                options.Add(underlay);
            }

            return options;
        }
    }
}
