using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Planning
{
    /// <summary>
    /// Stable, reflection-free comparison of desired resources. Address and peer collections are treated
    /// as sets so that reordering a manifest does not produce a plan.
    /// </summary>
    public static class DesiredResourceComparer
    {
        /// <summary>
        /// Performs the are interfaces equivalent operation.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        public static bool AreInterfacesEquivalent(InterfaceDesired? left, InterfaceDesired? right)
        {
            if (left is null || right is null)
            {
                return left is null && right is null;
            }

            return DescribeInterfaceChanges(left, right).Count == 0;
        }

        /// <summary>
        /// Performs the describe interface changes operation.
        /// </summary>
        /// <param name="current">The current.</param>
        /// <param name="desired">The desired.</param>
        /// <returns>The resulting collection.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static IReadOnlyList<string> DescribeInterfaceChanges(InterfaceDesired? current, InterfaceDesired desired)
        {
            ArgumentNullException.ThrowIfNull(desired);

            var changes = new List<string>();
            if (current is null)
            {
                changes.Add("new interface");
                return changes;
            }

            if (!string.Equals(current.Name, desired.Name, StringComparison.Ordinal))
            {
                changes.Add("name");
            }

            if (current.Kind != desired.Kind)
            {
                changes.Add("kind");
            }

            if (current.DesiredState != desired.DesiredState)
            {
                changes.Add("desired state");
            }

            if (current.AutoStart != desired.AutoStart)
            {
                changes.Add("autostart");
            }

            if (current.Mtu != desired.Mtu)
            {
                changes.Add("mtu");
            }

            if (!AddressesEquivalent(current.Addresses, desired.Addresses))
            {
                changes.Add("addresses");
            }

            if (current.AdoptExisting != desired.AdoptExisting)
            {
                changes.Add("adopt existing");
            }

            return changes;
        }

        /// <summary>
        /// True when applying the desired interface touches physical host networking, which always requires
        /// operator confirmation.
        /// </summary>
        public static bool HasPhysicalImpact(InterfaceDesired? current, InterfaceDesired desired)
        {
            ArgumentNullException.ThrowIfNull(desired);

            if (desired.Kind != InterfaceKind.Physical)
            {
                return false;
            }

            if (current is null || current.Kind != InterfaceKind.Physical)
            {
                return true;
            }

            return !string.Equals(current.Name, desired.Name, StringComparison.Ordinal) ||
                   current.DesiredState != desired.DesiredState ||
                   current.Mtu != desired.Mtu ||
                   !AddressesEquivalent(current.Addresses, desired.Addresses);
        }

        /// <summary>
        /// Performs the are tunnels equivalent operation.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        public static bool AreTunnelsEquivalent(TunnelDesired? left, TunnelDesired? right)
        {
            if (left is null || right is null)
            {
                return left is null && right is null;
            }

            return DescribeTunnelChanges(left, right).Count == 0;
        }

        /// <summary>
        /// Performs the describe tunnel changes operation.
        /// </summary>
        /// <param name="current">The current.</param>
        /// <param name="desired">The desired.</param>
        /// <returns>The resulting collection.</returns>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public static IReadOnlyList<string> DescribeTunnelChanges(TunnelDesired? current, TunnelDesired desired)
        {
            ArgumentNullException.ThrowIfNull(desired);

            var changes = new List<string>();
            if (current is null)
            {
                changes.Add("new tunnel");
                return changes;
            }

            if (!string.Equals(current.Name, desired.Name, StringComparison.Ordinal))
            {
                changes.Add("name");
            }

            if (current.Kind != desired.Kind)
            {
                changes.Add("kind");
            }

            if (current.DesiredState != desired.DesiredState)
            {
                changes.Add("desired state");
            }

            if (current.AutoStart != desired.AutoStart)
            {
                changes.Add("autostart");
            }

            if (current.Mtu != desired.Mtu)
            {
                changes.Add("mtu");
            }

            if (!StringSetsEquivalent(current.Addresses, desired.Addresses))
            {
                changes.Add("addresses");
            }

            if (!string.Equals(current.UnderlayInterface, desired.UnderlayInterface, StringComparison.Ordinal))
            {
                changes.Add("underlay interface");
            }

            if (!WireGuardSettingsEquivalent(current.WireGuard, desired.WireGuard))
            {
                changes.Add("wireguard settings");
            }

            if (!GreSettingsEquivalent(current.Gre, desired.Gre))
            {
                changes.Add("gre settings");
            }

            if (!IpIpSettingsEquivalent(current.IpIp, desired.IpIp))
            {
                changes.Add("ipip settings");
            }

            if (current.AdoptExisting != desired.AdoptExisting)
            {
                changes.Add("adopt existing");
            }

            return changes;
        }

        /// <summary>
        /// Performs the are secrets equivalent operation.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        public static bool AreSecretsEquivalent(SecretDescriptor? left, SecretDescriptor? right)
        {
            if (left is null || right is null)
            {
                return left is null && right is null;
            }

            return string.Equals(left.Id, right.Id, StringComparison.Ordinal) &&
                   string.Equals(left.Label, right.Label, StringComparison.Ordinal) &&
                   string.Equals(left.Sha256, right.Sha256, StringComparison.Ordinal);
        }

        /// <summary>
        /// Adds the resses equivalent.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        public static bool AddressesEquivalent(
            IReadOnlyList<InterfaceAddress>? left,
            IReadOnlyList<InterfaceAddress>? right)
        {
            var leftAddresses = left ?? [];
            var rightAddresses = right ?? [];
            if (leftAddresses.Count != rightAddresses.Count)
            {
                return false;
            }

            var leftKeys = leftAddresses.Select(AddressKey).OrderBy(static key => key, StringComparer.Ordinal).ToList();
            var rightKeys = rightAddresses.Select(AddressKey).OrderBy(static key => key, StringComparer.Ordinal).ToList();
            return leftKeys.SequenceEqual(rightKeys, StringComparer.Ordinal);
        }

        /// <summary>
        /// Performs the string sets equivalent operation.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        public static bool StringSetsEquivalent(IReadOnlyList<string>? left, IReadOnlyList<string>? right)
        {
            var leftValues = left ?? [];
            var rightValues = right ?? [];
            if (leftValues.Count != rightValues.Count)
            {
                return false;
            }

            var leftKeys = leftValues.OrderBy(static value => value, StringComparer.Ordinal).ToList();
            var rightKeys = rightValues.OrderBy(static value => value, StringComparer.Ordinal).ToList();
            return leftKeys.SequenceEqual(rightKeys, StringComparer.Ordinal);
        }

        /// <summary>
        /// Adds the ress key.
        /// </summary>
        /// <param name="address">The address.</param>
        /// <returns>The resulting string.</returns>
        private static string AddressKey(InterfaceAddress address)
        {
            return string.Concat(
                address.Cidr,
                "|",
                address.Owned ? "1" : "0",
                "|",
                address.Scope ?? string.Empty,
                "|",
                address.Label ?? string.Empty);
        }

        /// <summary>
        /// Performs the wire guard settings equivalent operation.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool WireGuardSettingsEquivalent(WireGuardSettings? left, WireGuardSettings? right)
        {
            var leftSettings = left ?? new WireGuardSettings();
            var rightSettings = right ?? new WireGuardSettings();

            if (leftSettings.ListenPort != rightSettings.ListenPort ||
                !string.Equals(leftSettings.PrivateKeyRef, rightSettings.PrivateKeyRef, StringComparison.Ordinal))
            {
                return false;
            }

            var leftPeers = leftSettings.Peers ?? [];
            var rightPeers = rightSettings.Peers ?? [];
            if (leftPeers.Count != rightPeers.Count)
            {
                return false;
            }

            var orderedLeft = leftPeers.OrderBy(static peer => peer.PublicKey, StringComparer.Ordinal).ToList();
            var orderedRight = rightPeers.OrderBy(static peer => peer.PublicKey, StringComparer.Ordinal).ToList();
            for (var index = 0; index < orderedLeft.Count; index++)
            {
                if (!WireGuardPeerEquivalent(orderedLeft[index], orderedRight[index]))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Performs the wire guard peer equivalent operation.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool WireGuardPeerEquivalent(WireGuardPeer left, WireGuardPeer right)
        {
            return string.Equals(left.PublicKey, right.PublicKey, StringComparison.Ordinal) &&
                   string.Equals(left.PresharedKeyRef, right.PresharedKeyRef, StringComparison.Ordinal) &&
                   string.Equals(left.Endpoint, right.Endpoint, StringComparison.Ordinal) &&
                   left.PersistentKeepalive == right.PersistentKeepalive &&
                   StringSetsEquivalent(left.AllowedIps, right.AllowedIps);
        }

        /// <summary>
        /// Performs the gre settings equivalent operation.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool GreSettingsEquivalent(GreSettings? left, GreSettings? right)
        {
            if (left is null || right is null)
            {
                return left is null && right is null;
            }

            return string.Equals(left.Local, right.Local, StringComparison.Ordinal) &&
                   string.Equals(left.Remote, right.Remote, StringComparison.Ordinal) &&
                   left.Ttl == right.Ttl &&
                   left.Key == right.Key;
        }

        /// <summary>
        /// Performs the ip ip settings equivalent operation.
        /// </summary>
        /// <param name="left">The left.</param>
        /// <param name="right">The right.</param>
        /// <returns>true when the operation succeeds; otherwise, false.</returns>
        private static bool IpIpSettingsEquivalent(IpIpSettings? left, IpIpSettings? right)
        {
            if (left is null || right is null)
            {
                return left is null && right is null;
            }

            return string.Equals(left.Local, right.Local, StringComparison.Ordinal) &&
                   string.Equals(left.Remote, right.Remote, StringComparison.Ordinal) &&
                   left.Ttl == right.Ttl;
        }
    }
}
