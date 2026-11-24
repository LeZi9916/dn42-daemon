using System.Globalization;

namespace Dn42Daemon.Core.Networking
{
    public static class IpCommandBuilder
    {
        public static string[] ShowLink(string name)
        {
            return ["-j", "-d", "link", "show", "dev", RequireName(name)];
        }

        public static string[] ShowAddress(string name)
        {
            return ["-j", "addr", "show", "dev", RequireName(name)];
        }

        public static string[] AddDummyLink(string name)
        {
            return ["link", "add", "name", RequireName(name), "type", "dummy"];
        }

        public static string[] DeleteLink(string name)
        {
            return ["link", "delete", "dev", RequireName(name)];
        }

        public static string[] SetLinkState(string name, bool up)
        {
            return ["link", "set", "dev", RequireName(name), up ? "up" : "down"];
        }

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

        public static string[] AddAddress(string name, string cidr)
        {
            return ["addr", "add", RequireCidr(cidr), "dev", RequireName(name)];
        }

        public static string[] ReplaceAddress(string name, string cidr)
        {
            return ["addr", "replace", RequireCidr(cidr), "dev", RequireName(name)];
        }

        public static string[] DeleteAddress(string name, string cidr)
        {
            return ["addr", "del", RequireCidr(cidr), "dev", RequireName(name)];
        }

        private static string RequireName(string name)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            return name;
        }

        private static string RequireCidr(string cidr)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(cidr);
            return cidr;
        }
    }
}
