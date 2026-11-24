using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Globalization;

namespace Dn42Daemon.Core.Tunnels
{
    /// <summary>IPIP tunnel provider backed by <c>ip tunnel</c>.</summary>
    public sealed class IpIpTunnelProvider : IpTunnelProviderBase
    {
        public IpIpTunnelProvider(TunnelContext context)
            : base(context)
        {
        }

        public override TunnelKind Kind => TunnelKind.IpIp;

        protected override IReadOnlyList<string> BuildTunnelOptions(TunnelDesired desired)
        {
            var settings = desired.IpIp ??
                           throw new TunnelConfigurationException(
                               $"IPIP tunnel '{desired.Name}' requires IPIP settings.");

            ValidateEndpointAddress(desired.Name, settings.Local, "local");
            ValidateEndpointAddress(desired.Name, settings.Remote, "remote");

            if (!NetworkRules.IsValidTtl(settings.Ttl))
            {
                throw new TunnelConfigurationException(
                    string.Concat(
                        "IPIP tunnel '",
                        desired.Name,
                        "' has an invalid TTL ",
                        settings.Ttl?.ToString(CultureInfo.InvariantCulture) ?? "<null>",
                        "."));
            }

            var options = new List<string>
            {
                "mode",
                "ipip",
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

            if (desired.UnderlayInterface is { } underlay)
            {
                options.Add("dev");
                options.Add(underlay);
            }

            return options;
        }
    }
}
