using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking;
using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Tests
{
    public sealed class InterfaceProcessCall
    {
        public required string FileName { get; init; }

        public required IReadOnlyList<string> Arguments { get; init; }

        public string Display => FileName + " " + string.Join(' ', Arguments);
    }

    public sealed class InterfaceScriptedProcessRunner : IProcessRunner
    {
        private readonly Func<InterfaceProcessCall, ProcessResult> _handler;

        public InterfaceScriptedProcessRunner(Func<InterfaceProcessCall, ProcessResult> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            _handler = handler;
        }

        public List<InterfaceProcessCall> Calls { get; } = [];

        public static ProcessResult Ok(string output = "")
        {
            return new ProcessResult { ExitCode = 0, StandardOutput = output };
        }

        public static ProcessResult Error(string message, int exitCode = 1)
        {
            return new ProcessResult { ExitCode = exitCode, StandardError = message };
        }

        public Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            var call = new InterfaceProcessCall
            {
                FileName = fileName,
                Arguments = [.. arguments]
            };

            Calls.Add(call);
            return Task.FromResult(_handler(call));
        }
    }

    public static class InterfaceJson
    {
        public const string DummyLink = """
            [
              {
                "ifindex": 7,
                "ifname": "dn42-dummy0",
                "flags": ["BROADCAST", "NOARP", "UP", "LOWER_UP"],
                "mtu": 1500,
                "operstate": "UNKNOWN",
                "link_type": "ether",
                "linkinfo": { "info_kind": "dummy", "info_data": {} }
              }
            ]
            """;

        public const string DummyAddress = """
            [
              {
                "ifindex": 7,
                "ifname": "dn42-dummy0",
                "flags": ["BROADCAST", "NOARP", "UP", "LOWER_UP"],
                "mtu": 1500,
                "operstate": "UNKNOWN",
                "link_type": "ether",
                "addr_info": [
                  {
                    "family": "inet",
                    "local": "10.100.0.1",
                    "prefixlen": 32,
                    "scope": "global",
                    "label": "dn42-dummy0"
                  },
                  {
                    "family": "inet6",
                    "local": "fe80::1",
                    "prefixlen": 64,
                    "scope": "link"
                  }
                ]
              }
            ]
            """;

        public const string PhysicalLink = """
            [
              {
                "ifindex": 2,
                "ifname": "eth0",
                "flags": ["BROADCAST", "MULTICAST", "UP", "LOWER_UP"],
                "mtu": 1500,
                "operstate": "UP",
                "link_type": "ether"
              }
            ]
            """;

        public const string PhysicalAddress = """
            [
              {
                "ifindex": 2,
                "ifname": "eth0",
                "flags": ["BROADCAST", "MULTICAST", "UP", "LOWER_UP"],
                "mtu": 1500,
                "operstate": "UP",
                "link_type": "ether",
                "addr_info": [
                  {
                    "family": "inet",
                    "local": "10.100.0.1",
                    "prefixlen": 32,
                    "scope": "global",
                    "label": "eth0"
                  },
                  {
                    "family": "inet",
                    "local": "192.168.1.5",
                    "prefixlen": 24,
                    "scope": "global",
                    "label": "eth0"
                  }
                ]
              }
            ]
            """;

        public const string MissingInterface = "Device \"dn42-dummy0\" does not exist.";
    }

    public static class InterfaceStates
    {
        public static InterfaceAddress Address(string cidr, bool owned = true)
        {
            return new InterfaceAddress { Cidr = cidr, Owned = owned };
        }

        public static InterfaceDesired DummyDesired(
            string name,
            int? mtu,
            DesiredPresence desiredState,
            params string[] addresses)
        {
            return new InterfaceDesired
            {
                Id = name,
                Name = name,
                Kind = InterfaceKind.Dummy,
                DesiredState = desiredState,
                AutoStart = true,
                Mtu = mtu,
                Addresses = [.. addresses.Select(static cidr => new InterfaceAddress { Cidr = cidr })]
            };
        }

        public static InterfaceDesired DummyDesired(string name, int? mtu, params string[] addresses)
        {
            return DummyDesired(name, mtu, DesiredPresence.Up, addresses);
        }

        public static InterfaceDesired PhysicalDesired(
            string name,
            int? mtu,
            DesiredPresence desiredState,
            bool adoptExisting,
            params string[] addresses)
        {
            return new InterfaceDesired
            {
                Id = name,
                Name = name,
                Kind = InterfaceKind.Physical,
                DesiredState = desiredState,
                AutoStart = true,
                Mtu = mtu,
                AdoptExisting = adoptExisting,
                Addresses = [.. addresses.Select(static cidr => new InterfaceAddress { Cidr = cidr })]
            };
        }

        public static NetworkInterfaceState Missing(string name, InterfaceKind kind)
        {
            return new NetworkInterfaceState
            {
                Name = name,
                Kind = kind,
                Exists = false
            };
        }

        public static NetworkInterfaceState Dummy(
            string name,
            int? mtu,
            bool up,
            IReadOnlyList<string> addresses,
            IReadOnlyList<string>? managed = null)
        {
            return new NetworkInterfaceState
            {
                Name = name,
                Kind = InterfaceKind.Dummy,
                Exists = true,
                Up = up,
                Mtu = mtu,
                Addresses = [.. addresses],
                ManagedAddresses = [.. managed ?? addresses]
            };
        }

        public static NetworkInterfaceState Physical(
            string name,
            int? mtu,
            bool up,
            IReadOnlyList<string> addresses,
            IReadOnlyList<string>? managed = null)
        {
            return new NetworkInterfaceState
            {
                Name = name,
                Kind = InterfaceKind.Physical,
                Exists = true,
                Up = up,
                Mtu = mtu,
                Addresses = [.. addresses],
                ManagedAddresses = [.. managed ?? []]
            };
        }
    }
}
