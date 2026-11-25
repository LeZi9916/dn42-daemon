using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using System.Net;

namespace Dn42Daemon.Daemon.Hosting
{
    /// <summary>
    /// Evaluates whether a remote address is permitted to access the daemon API.
    /// </summary>
    public sealed class IpAccessControl
    {
        /// <summary>
        /// The parsed CIDR networks that are explicitly allowed.
        /// </summary>
        private readonly IReadOnlyList<IPNetwork> _allowedNetworks;

        /// <summary>
        /// Initializes a new instance of the <see cref="IpAccessControl"/> class.
        /// </summary>
        /// <param name="allowedCidrs">The CIDR strings to allow in addition to loopback addresses.</param>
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

        /// <summary>
        /// Determines whether a remote address is allowed to access the daemon.
        /// </summary>
        /// <param name="remoteAddress">The remote address to evaluate.</param>
        /// <returns><see langword="true"/> when the address is loopback or matches an allowed CIDR; otherwise <see langword="false"/>.</returns>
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
