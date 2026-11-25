using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Process;
using System.ComponentModel;
using System.Globalization;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Reconciles one <see cref="InterfaceDesired"/> against the live kernel state by running
    /// <c>ip</c> with explicit argument lists (never through a shell).
    /// </summary>
    /// <remarks>
    /// Ownership rules:
    /// physical interfaces are never created or deleted, only owned addresses are added or removed,
    /// and an address is only removed from a physical interface when it is known to be managed
    /// (<see cref="NetworkInterfaceState.ManagedAddresses"/> or
    /// <see cref="InterfaceApplyContext.PreviouslyManagedAddresses"/>). Virtual interfaces
    /// (<see cref="InterfaceKind.Dummy"/> and <see cref="InterfaceKind.Anycast"/>) are created as
    /// dummy links and are fully managed: every stale address of such a link is removed.
    /// IPv6 link-local addresses are never managed or removed.
    /// </remarks>
    public sealed class InterfaceManager
    {
        /// <summary>
        /// Stores the  runner.
        /// </summary>
        private readonly IProcessRunner _runner;

        /// <summary>
        /// Initializes a new instance of the InterfaceManager class.
        /// </summary>
        /// <param name="runner">The runner.</param>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public InterfaceManager(IProcessRunner runner)
        {
            ArgumentNullException.ThrowIfNull(runner);
            _runner = runner;
        }

        /// <summary>
        /// Reads the interface manager.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <param name="context">The context.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="NetworkManagementException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public async Task<NetworkInterfaceState> ReadAsync(
            InterfaceDesired desired,
            InterfaceApplyContext? context = null,
            CancellationToken cancellationToken = default)
        {
            ValidateDesired(desired);
            context ??= InterfaceApplyContext.Default;

            var link = await RunIpAsync(context, IpCommandBuilder.ShowLink(desired.Name), cancellationToken)
                .ConfigureAwait(false);
            if (link.ExitCode != 0)
            {
                if (link.TimedOut)
                {
                    throw new NetworkManagementException($"Timed out while reading interface '{desired.Name}'.");
                }

                var error = link.StandardError.Trim();
                if (error.Length > 0 && !error.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
                {
                    throw new NetworkManagementException($"Unable to read interface '{desired.Name}': {error}");
                }

                return new NetworkInterfaceState
                {
                    Name = desired.Name,
                    Kind = desired.Kind,
                    Exists = false
                };
            }

            var addresses = await RunIpAsync(context, IpCommandBuilder.ShowAddress(desired.Name), cancellationToken)
                .ConfigureAwait(false);
            if (addresses.ExitCode != 0)
            {
                throw new NetworkManagementException(
                    $"Unable to read addresses for '{desired.Name}': {ProcessOutput.Describe(addresses)}");
            }

            return IpStateParser.Parse(desired, link.StandardOutput, addresses.StandardOutput);
        }

        /// <summary>
        /// Applies the configuration.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <param name="live">The live.</param>
        /// <param name="context">The context.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="NetworkManagementException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public async Task<InterfaceApplyResult> ApplyAsync(
            InterfaceDesired desired,
            NetworkInterfaceState? live,
            InterfaceApplyContext context,
            CancellationToken cancellationToken = default)
        {
            ValidateDesired(desired);
            ArgumentNullException.ThrowIfNull(context);
            live ??= await ReadAsync(desired, context, cancellationToken).ConfigureAwait(false);

            if (!string.Equals(live.Name, desired.Name, StringComparison.Ordinal))
            {
                throw new NetworkManagementException(
                    $"Live state describes '{live.Name}' but '{desired.Name}' was requested.");
            }

            var commands = new List<NetworkCommand>();
            var inverseBlocks = new List<List<NetworkCommand>>();
            var added = new List<string>();
            var removed = new List<string>();
            var linkCreated = false;
            var linkDeleted = false;
            var linkWasUp = live.Exists ? live.Up : (bool?)null;
            var mtuBefore = live.Mtu;

            async Task RunCommandAsync(NetworkCommand command, params NetworkCommand[] inverse)
            {
                commands.Add(command);
                if (!context.DryRun)
                {
                    var result = await RunIpAsync(context, command.Arguments, cancellationToken).ConfigureAwait(false);
                    if (result.ExitCode != 0)
                    {
                        throw new NetworkManagementException(
                            $"Command '{command.Display}' failed with exit code " +
                            $"{result.ExitCode.ToString(CultureInfo.InvariantCulture)}: {ProcessOutput.Describe(result)}");
                    }
                }

                if (inverse.Length > 0)
                {
                    inverseBlocks.Add([.. inverse]);
                }
            }

            InterfaceApplyResult BuildResult(
                bool exists,
                bool up,
                int? mtu,
                IReadOnlyList<string> addresses)
            {
                var changeSet = new InterfaceChangeSet
                {
                    InterfaceName = desired.Name,
                    Changed = commands.Count > 0,
                    LinkCreated = linkCreated,
                    LinkDeleted = linkDeleted,
                    LinkWasUp = linkWasUp,
                    LinkIsUp = exists ? up : null,
                    MtuBefore = mtuBefore,
                    MtuAfter = exists ? mtu : null,
                    AddressesAdded = added,
                    AddressesRemoved = removed,
                    Commands = commands,
                    InverseCommands = FlattenInverse(inverseBlocks)
                };

                var state = new NetworkInterfaceState
                {
                    Name = desired.Name,
                    Kind = desired.Kind,
                    Exists = exists,
                    Up = exists && up,
                    Mtu = exists ? mtu : null,
                    Addresses = [.. addresses],
                    ManagedAddresses = exists
                        ? IpStateParser.ComputeManagedAddresses(desired, desired.Kind, addresses)
                        : []
                };

                return new InterfaceApplyResult
                {
                    InterfaceName = desired.Name,
                    PreviousState = live,
                    State = state,
                    Changes = changeSet
                };
            }

            if (!live.Exists && desired.DesiredState == DesiredPresence.Absent)
            {
                return BuildResult(false, false, null, []);
            }

            if (live.Exists && !desired.AdoptExisting && !IsManaged(desired, live))
            {
                throw new NetworkManagementException(
                    $"Interface '{desired.Name}' exists but is not managed by dn42-daemon. " +
                    "Set AdoptExisting=true to take over the existing interface.");
            }

            if (desired.Kind == InterfaceKind.Physical && !live.Exists)
            {
                throw new NetworkManagementException(
                    $"Physical interface '{desired.Name}' does not exist and cannot be created by dn42-daemon.");
            }

            if (desired.DesiredState == DesiredPresence.Absent)
            {
                if (desired.Kind == InterfaceKind.Physical)
                {
                    foreach (var cidr in ComputeRemovalCandidates(desired, live, context, releasingAll: true))
                    {
                        await RunCommandAsync(
                            NetworkCommand.Ip(
                                IpCommandBuilder.DeleteAddress(desired.Name, cidr),
                                $"release address {cidr} from {desired.Name}"),
                            NetworkCommand.Ip(
                                IpCommandBuilder.AddAddress(desired.Name, cidr),
                                $"restore address {cidr} on {desired.Name}",
                                bestEffort: true)).ConfigureAwait(false);
                        removed.Add(cidr);
                    }

                    return BuildResult(
                        live.Exists,
                        live.Up,
                        live.Mtu,
                        ApplyRemovals(live.Addresses, removed));
                }

                if (live.Exists)
                {
                    await RunCommandAsync(
                        NetworkCommand.Ip(
                            IpCommandBuilder.DeleteLink(desired.Name),
                            $"delete interface {desired.Name}"),
                        [.. BuildRecreateCommands(desired, live)]).ConfigureAwait(false);
                    linkDeleted = true;
                }

                return BuildResult(false, false, null, []);
            }

            if (!live.Exists)
            {
                await RunCommandAsync(
                    NetworkCommand.Ip(
                        IpCommandBuilder.AddDummyLink(desired.Name),
                        $"create dummy interface {desired.Name}"),
                    NetworkCommand.Ip(
                        IpCommandBuilder.DeleteLink(desired.Name),
                        $"remove interface {desired.Name}",
                        bestEffort: true)).ConfigureAwait(false);
                linkCreated = true;
            }

            if (desired.Mtu is int targetMtu && (linkCreated || live.Mtu != targetMtu))
            {
                NetworkCommand[] inverseMtu = !linkCreated && live.Mtu is int previousMtu
                    ?
                    [
                        NetworkCommand.Ip(
                            IpCommandBuilder.SetMtu(desired.Name, previousMtu),
                            $"restore mtu {previousMtu.ToString(CultureInfo.InvariantCulture)} on {desired.Name}",
                            bestEffort: true)
                    ]
                    : [];
                await RunCommandAsync(
                    NetworkCommand.Ip(
                        IpCommandBuilder.SetMtu(desired.Name, targetMtu),
                        $"set mtu {targetMtu.ToString(CultureInfo.InvariantCulture)} on {desired.Name}"),
                    inverseMtu).ConfigureAwait(false);
            }

            var current = new List<string>();
            if (!linkCreated)
            {
                current.AddRange(live.Addresses);
            }

            var currentKeys = new HashSet<string>(current.Select(CidrValues.Normalize), StringComparer.Ordinal);
            foreach (var address in desired.Addresses)
            {
                if (!address.Owned || !CidrValues.TryParse(address.Cidr, out var parsed, out var prefixLength))
                {
                    continue;
                }

                var cidr = CidrValues.Format(parsed, prefixLength);
                if (!currentKeys.Add(cidr))
                {
                    continue;
                }

                NetworkCommand[] inverseAdd = linkCreated
                    ? []
                    :
                    [
                        NetworkCommand.Ip(
                            IpCommandBuilder.DeleteAddress(desired.Name, cidr),
                            $"remove address {cidr} from {desired.Name}",
                            bestEffort: true)
                    ];
                await RunCommandAsync(
                    NetworkCommand.Ip(
                        IpCommandBuilder.AddAddress(desired.Name, cidr),
                        $"add address {cidr} to {desired.Name}"),
                    inverseAdd).ConfigureAwait(false);
                added.Add(cidr);
                current.Add(cidr);
            }

            foreach (var cidr in ComputeRemovalCandidates(desired, live, context, releasingAll: false))
            {
                await RunCommandAsync(
                    NetworkCommand.Ip(
                        IpCommandBuilder.DeleteAddress(desired.Name, cidr),
                        $"remove address {cidr} from {desired.Name}"),
                    NetworkCommand.Ip(
                        IpCommandBuilder.AddAddress(desired.Name, cidr),
                        $"restore address {cidr} on {desired.Name}",
                        bestEffort: true)).ConfigureAwait(false);
                removed.Add(cidr);
                currentKeys.Remove(cidr);
                current = ApplyRemovals(current, [cidr]);
            }

            var targetUp = desired.DesiredState == DesiredPresence.Up;
            if (linkCreated || live.Up != targetUp)
            {
                NetworkCommand[] inverseState = linkCreated
                    ? []
                    :
                    [
                        NetworkCommand.Ip(
                            IpCommandBuilder.SetLinkState(desired.Name, live.Up),
                            $"restore link state of {desired.Name}",
                            bestEffort: true)
                    ];
                await RunCommandAsync(
                    NetworkCommand.Ip(
                        IpCommandBuilder.SetLinkState(desired.Name, targetUp),
                        $"set interface {desired.Name} {(targetUp ? "up" : "down")}"),
                    inverseState).ConfigureAwait(false);
            }

            current.Sort(StringComparer.Ordinal);
            var mtuAfter = desired.Mtu ?? live.Mtu;
            return BuildResult(true, targetUp, mtuAfter, current);
        }

        /// <summary>
        /// Builds the recreate commands.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <param name="live">The live.</param>
        /// <returns>The resulting collection.</returns>
        private static List<NetworkCommand> BuildRecreateCommands(
            InterfaceDesired desired,
            NetworkInterfaceState live)
        {
            var inverse = new List<NetworkCommand>();
            if (live.Kind != InterfaceKind.Physical)
            {
                inverse.Add(NetworkCommand.Ip(
                    IpCommandBuilder.AddDummyLink(desired.Name),
                    $"recreate interface {desired.Name}",
                    bestEffort: true));
            }

            if (live.Mtu is int mtu)
            {
                inverse.Add(NetworkCommand.Ip(
                    IpCommandBuilder.SetMtu(desired.Name, mtu),
                    $"restore mtu {mtu.ToString(CultureInfo.InvariantCulture)} on {desired.Name}",
                    bestEffort: true));
            }

            foreach (var address in live.Addresses)
            {
                if (CidrValues.TryParse(address, out var parsed, out _) && CidrValues.IsLinkLocal(parsed))
                {
                    continue;
                }

                inverse.Add(NetworkCommand.Ip(
                    IpCommandBuilder.AddAddress(desired.Name, address),
                    $"restore address {address} on {desired.Name}",
                    bestEffort: true));
            }

            if (live.Up)
            {
                inverse.Add(NetworkCommand.Ip(
                    IpCommandBuilder.SetLinkState(desired.Name, up: true),
                    $"restore link state of {desired.Name}",
                    bestEffort: true));
            }

            return inverse;
        }

        /// <summary>
        /// Computes the removal candidates.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <param name="live">The live.</param>
        /// <param name="context">The context.</param>
        /// <param name="releasingAll">The releasing all.</param>
        /// <returns>The resulting collection.</returns>
        private static List<string> ComputeRemovalCandidates(
            InterfaceDesired desired,
            NetworkInterfaceState live,
            InterfaceApplyContext context,
            bool releasingAll)
        {
            if (!live.Exists)
            {
                return [];
            }

            var present = new HashSet<string>(live.Addresses.Select(CidrValues.Normalize), StringComparer.Ordinal);
            var keep = new HashSet<string>(StringComparer.Ordinal);
            if (!releasingAll)
            {
                foreach (var address in desired.Addresses)
                {
                    if (address.Owned && CidrValues.TryParse(address.Cidr, out var parsed, out var prefixLength))
                    {
                        keep.Add(CidrValues.Format(parsed, prefixLength));
                    }
                }
            }

            var candidates = new List<string>();
            if (desired.Kind != InterfaceKind.Physical)
            {
                candidates.AddRange(live.Addresses);
            }

            candidates.AddRange(live.ManagedAddresses);
            candidates.AddRange(context.PreviouslyManagedAddresses);

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in candidates)
            {
                if (!CidrValues.TryParse(candidate, out var parsed, out var prefixLength) ||
                    CidrValues.IsLinkLocal(parsed))
                {
                    continue;
                }

                var cidr = CidrValues.Format(parsed, prefixLength);
                if (keep.Contains(cidr) || !present.Contains(cidr) || !seen.Add(cidr))
                {
                    continue;
                }

                result.Add(cidr);
            }

            result.Sort(StringComparer.Ordinal);
            return result;
        }

        /// <summary>
        /// Applies the removals.
        /// </summary>
        /// <param name="addresses">The addresses.</param>
        /// <param name="removed">The removed.</param>
        /// <returns>The resulting collection.</returns>
        private static List<string> ApplyRemovals(IReadOnlyList<string> addresses, IReadOnlyList<string> removed)
        {
            var excluded = new HashSet<string>(removed, StringComparer.Ordinal);
            var result = new List<string>();
            foreach (var address in addresses)
            {
                if (!excluded.Contains(CidrValues.Normalize(address)))
                {
                    result.Add(address);
                }
            }

            result.Sort(StringComparer.Ordinal);
            return result;
        }

        /// <summary>
        /// Performs the flatten inverse operation.
        /// </summary>
        /// <param name="blocks">The blocks.</param>
        /// <returns>The resulting collection.</returns>
        private static List<NetworkCommand> FlattenInverse(List<List<NetworkCommand>> blocks)
        {
            var result = new List<NetworkCommand>();
            for (var index = blocks.Count - 1; index >= 0; index--)
            {
                result.AddRange(blocks[index]);
            }

            return result;
        }

        /// <summary>
        /// Determines whether managed.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <param name="live">The live.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IsManaged(InterfaceDesired desired, NetworkInterfaceState live)
        {
            if (!live.Exists)
            {
                return true;
            }

            if (live.ManagedAddresses.Count > 0)
            {
                return true;
            }

            return desired.Kind != InterfaceKind.Physical && live.Kind != InterfaceKind.Physical;
        }

        /// <summary>
        /// Validates the desired.
        /// </summary>
        /// <param name="desired">The desired.</param>
        /// <exception cref="NetworkValidationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private static void ValidateDesired(InterfaceDesired desired)
        {
            ArgumentNullException.ThrowIfNull(desired);
            if (!PathRules.IsValidInterfaceName(desired.Name))
            {
                throw new NetworkValidationException($"Invalid interface name '{desired.Name}'.");
            }

            if (!NetworkRules.IsValidMtu(desired.Mtu))
            {
                throw new NetworkValidationException(
                    $"Invalid MTU '{desired.Mtu?.ToString(CultureInfo.InvariantCulture)}' for interface '{desired.Name}'.");
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var address in desired.Addresses)
            {
                if (address is null)
                {
                    throw new NetworkValidationException(
                        $"Interface '{desired.Name}' contains an empty address entry.");
                }

                if (!CidrValues.TryParse(address.Cidr, out var parsed, out var prefixLength))
                {
                    throw new NetworkValidationException(
                        $"Invalid address '{address.Cidr}' on interface '{desired.Name}'.");
                }

                if (!seen.Add(CidrValues.Format(parsed, prefixLength)))
                {
                    throw new NetworkValidationException(
                        $"Duplicate address '{address.Cidr}' on interface '{desired.Name}'.");
                }
            }
        }

        /// <summary>
        /// Runs the ip.
        /// </summary>
        /// <param name="context">The context.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="NetworkManagementException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private async Task<ProcessResult> RunIpAsync(
            InterfaceApplyContext context,
            IReadOnlyList<string> arguments,
            CancellationToken cancellationToken)
        {
            try
            {
                return await _runner.RunAsync(
                    context.IpExecutablePath,
                    arguments,
                    context.CommandTimeout,
                    null,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Win32Exception exception)
            {
                throw new NetworkManagementException(
                    $"Unable to execute '{context.IpExecutablePath}': {exception.Message}",
                    exception);
            }
        }
    }
}
