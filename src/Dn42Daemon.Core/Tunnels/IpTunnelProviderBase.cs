using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;

namespace Dn42Daemon.Core.Tunnels
{    /// <summary>
     /// Shared apply logic for <c>ip tunnel</c>-based tunnels (GRE and IPIP). Updating an existing tunnel
     /// uses <c>ip tunnel change</c>; when the kernel rejects the change the tunnel is deleted and created
     /// again, which is reported as <see cref="TunnelApplyOutcome.Recreated"/>.
     /// </summary>
    public abstract class IpTunnelProviderBase : TunnelProviderBase
    {
        protected IpTunnelProviderBase(TunnelContext context)
            : base(context)
        {
        }

        public override async Task<TunnelApplyResult> ApplyAsync(
            TunnelDesired desired,
            CancellationToken cancellationToken = default)
        {
            ValidateTunnel(desired);
            if (desired.Kind != Kind)
            {
                throw new TunnelConfigurationException(
                    $"Tunnel '{desired.Name}' is not a {Kind} tunnel.");
            }

            if (desired.DesiredState == DesiredPresence.Absent)
            {
                await DeleteAsync(desired.Name, cancellationToken).ConfigureAwait(false);
                return CreateResult(desired, TunnelApplyOutcome.Deleted);
            }

            var options = BuildTunnelOptions(desired);
            var existing = await ReadLinkAsync(desired.Name, cancellationToken).ConfigureAwait(false);
            var adopted = false;
            if (existing is not null && existing.Kind != Kind)
            {
                if (!desired.AdoptExisting)
                {
                    throw new TunnelConflictException(desired.Name, Kind, existing.Kind);
                }

                await RunIpCheckedAsync(["link", "del", "dev", desired.Name], cancellationToken)
                    .ConfigureAwait(false);
                existing = null;
                adopted = true;
            }

            TunnelApplyOutcome outcome;
            if (existing is null)
            {
                await RunIpCheckedAsync(BuildIpArguments("add", desired.Name, options), cancellationToken)
                    .ConfigureAwait(false);
                outcome = adopted ? TunnelApplyOutcome.Recreated : TunnelApplyOutcome.Created;
            }
            else
            {
                var changed = await RunIpAsync(BuildIpArguments("change", desired.Name, options), cancellationToken)
                    .ConfigureAwait(false);
                if (changed.TimedOut || changed.ExitCode != 0)
                {
                    await DeleteLinkAsync(desired.Name, cancellationToken).ConfigureAwait(false);
                    await RunIpCheckedAsync(BuildIpArguments("add", desired.Name, options), cancellationToken)
                        .ConfigureAwait(false);
                    outcome = TunnelApplyOutcome.Recreated;
                }
                else
                {
                    outcome = TunnelApplyOutcome.Updated;
                }
            }

            await ApplyAddressesAsync(desired, cancellationToken).ConfigureAwait(false);
            await ApplyLinkSettingsAsync(desired, cancellationToken).ConfigureAwait(false);
            return CreateResult(desired, outcome);
        }

        protected override IReadOnlyList<string> GetDeleteArguments(string name)
        {
            return ["tunnel", "del", name];
        }

        protected static void ValidateEndpointAddress(string tunnelName, string value, string role)
        {
            if (!NetworkRules.TryParseAddress(value, out _))
            {
                throw new TunnelConfigurationException(
                    $"Tunnel '{tunnelName}' has an invalid {role} address '{value}'.");
            }
        }

        /// <summary>
        /// Builds and validates the <c>ip tunnel</c> options after the tunnel name, for example
        /// <c>mode gre local 10.0.0.1 remote 10.0.0.2 ttl 64</c>.
        /// </summary>
        protected abstract IReadOnlyList<string> BuildTunnelOptions(TunnelDesired desired);
    }
}
