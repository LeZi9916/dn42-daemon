using System.Globalization;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Provides helper methods for ip command builder.
    /// </summary>
    public static class IpCommandBuilder
    {
        /// <summary>
        /// Performs the show link operation.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The result of the operation.</returns>
        public static string[] ShowLink(string name)
        {
            return ["-j", "-d", "link", "show", "dev", RequireName(name)];
        }

        /// <summary>
        /// Performs the show address operation.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The result of the operation.</returns>
        public static string[] ShowAddress(string name)
        {
            return ["-j", "addr", "show", "dev", RequireName(name)];
        }

        /// <summary>
        /// Adds the dummy link.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The result of the operation.</returns>
        public static string[] AddDummyLink(string name)
        {
            return ["link", "add", "name", RequireName(name), "type", "dummy"];
        }

        /// <summary>
        /// Deletes the link.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The result of the operation.</returns>
        public static string[] DeleteLink(string name)
        {
            return ["link", "delete", "dev", RequireName(name)];
        }

        /// <summary>
        /// Sets the link state.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="up">The up.</param>
        /// <returns>The result of the operation.</returns>
        public static string[] SetLinkState(string name, bool up)
        {
            return ["link", "set", "dev", RequireName(name), up ? "up" : "down"];
        }

        /// <summary>
        /// Sets the mtu.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="mtu">The mtu.</param>
        /// <returns>The result of the operation.</returns>
        public static string[] SetMtu(string name, int mtu)
        {
            return
            [
                "link",
                "set",
                "dev",
                RequireName(name),
                "mtu",
                mtu.ToString(CultureInfo.InvariantCulture)
            ];
        }

        /// <summary>
        /// Adds the address.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="cidr">The cidr.</param>
        /// <returns>The result of the operation.</returns>
        public static string[] AddAddress(string name, string cidr)
        {
            return ["addr", "add", RequireCidr(cidr), "dev", RequireName(name)];
        }

        /// <summary>
        /// Replaces the address.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="cidr">The cidr.</param>
        /// <returns>The result of the operation.</returns>
        public static string[] ReplaceAddress(string name, string cidr)
        {
            return ["addr", "replace", RequireCidr(cidr), "dev", RequireName(name)];
        }

        /// <summary>
        /// Deletes the address.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="cidr">The cidr.</param>
        /// <returns>The result of the operation.</returns>
        public static string[] DeleteAddress(string name, string cidr)
        {
            return ["addr", "del", RequireCidr(cidr), "dev", RequireName(name)];
        }

        /// <summary>
        /// Requires the name.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private static string RequireName(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return name;
        }

        /// <summary>
        /// Requires the cidr.
        /// </summary>
        /// <param name="cidr">The cidr.</param>
        /// <returns>The resulting string.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private static string RequireCidr(string cidr)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cidr);
            return cidr;
        }
    }
}
