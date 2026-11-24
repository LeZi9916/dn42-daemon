using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Net;

namespace Dn42Daemon.Daemon.Hosting
{
    public sealed class IpAccessControl
    {
        private readonly IReadOnlyList<IPNetwork> _allowedNetworks;

        public IpAccessControl(IReadOnlyList<string> allowedCidrs)
        {
            var networks = new List<IPNetwork>();
            foreach (var cidr in allowedCidrs)
            {
                if (NetworkRules.TryParseCidr(cidr, out var network))
                {
                    networks.Add(network);
                }
            }

            _allowedNetworks = networks;
        }

        public bool IsAllowed(IPAddress? remoteAddress)
        {
            if (remoteAddress is null)
            {
                return false;
            }

            if (IPAddress.IsLoopback(remoteAddress))
            {
                return true;
            }

            foreach (var network in _allowedNetworks)
            {
                if (network.Contains(remoteAddress))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
