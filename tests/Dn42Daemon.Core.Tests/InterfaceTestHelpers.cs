using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking;
using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Provides the interface process call implementation used by tests.
    /// </summary>
    public sealed class InterfaceProcessCall
    {
        /// <summary>
        /// Gets or sets the file name.
        /// </summary>
        public required string FileName { get; init; }

        /// <summary>
        /// Gets or sets the arguments.
        /// </summary>
        public required IReadOnlyList<string> Arguments { get; init; }

        /// <summary>
        /// Gets the display.
        /// </summary>
        public string Display => FileName + " " + string.Join(' ', Arguments);
    }

    /// <summary>
    /// Provides the interface scripted process runner implementation used by tests.
    /// </summary>
    public sealed class InterfaceScriptedProcessRunner : IProcessRunner
    {
        /// <summary>
        /// Stores the _handler value used by tests.
        /// </summary>
        private readonly Func<InterfaceProcessCall, ProcessResult> _handler;

        /// <summary>
        /// Initializes a new instance of the InterfaceScriptedProcessRunner class.
        /// </summary>
        /// <param name="handler">The handler.</param>
        public InterfaceScriptedProcessRunner(Func<InterfaceProcessCall, ProcessResult> handler)
        {
            ArgumentNullException.ThrowIfNull(handler);
            _handler = handler;
        }

        /// <summary>
        /// Gets the calls.
        /// </summary>
        public List<InterfaceProcessCall> Calls { get; } = [];

        /// <summary>
        /// Performs ok.
        /// </summary>
        /// <param name="output">The output.</param>
        /// <returns>The computed result.</returns>
        public static ProcessResult Ok(string output = "")
        {
            return new ProcessResult { ExitCode = 0, StandardOutput = output };
        }

        /// <summary>
        /// Performs error.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="exitCode">The exit code.</param>
        /// <returns>The computed result.</returns>
        public static ProcessResult Error(string message, int exitCode = 1)
        {
            return new ProcessResult { ExitCode = exitCode, StandardError = message };
        }

        /// <summary>
        /// Performs run async.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="timeout">The timeout.</param>
        /// <param name="workingDirectory">The working directory.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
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

    /// <summary>
    /// Provides the interface json implementation used by tests.
    /// </summary>
    public static class InterfaceJson
    {
        /// <summary>
        /// Defines the DummyLink value used by tests.
        /// </summary>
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

        /// <summary>
        /// Defines the DummyAddress value used by tests.
        /// </summary>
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

        /// <summary>
        /// Defines the PhysicalLink value used by tests.
        /// </summary>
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

        /// <summary>
        /// Defines the PhysicalAddress value used by tests.
        /// </summary>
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

        /// <summary>
        /// Defines the MissingInterface value used by tests.
        /// </summary>
        public const string MissingInterface = "Device \"dn42-dummy0\" does not exist.";
    }

    /// <summary>
    /// Provides the interface states implementation used by tests.
    /// </summary>
    public static class InterfaceStates
    {
        /// <summary>
        /// Performs address.
        /// </summary>
        /// <param name="cidr">The cidr.</param>
        /// <param name="owned">The owned.</param>
        /// <returns>The computed result.</returns>
        public static InterfaceAddress Address(string cidr, bool owned = true)
        {
            return new InterfaceAddress { Cidr = cidr, Owned = owned };
        }

        /// <summary>
        /// Performs dummy desired.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="mtu">The mtu.</param>
        /// <param name="desiredState">The desired state.</param>
        /// <param name="addresses">The collection of addresses.</param>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Performs dummy desired.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="mtu">The mtu.</param>
        /// <param name="addresses">The collection of addresses.</param>
        /// <returns>The computed result.</returns>
        public static InterfaceDesired DummyDesired(string name, int? mtu, params string[] addresses)
        {
            return DummyDesired(name, mtu, DesiredPresence.Up, addresses);
        }

        /// <summary>
        /// Performs physical desired.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="mtu">The mtu.</param>
        /// <param name="desiredState">The desired state.</param>
        /// <param name="adoptExisting">The adopt existing.</param>
        /// <param name="addresses">The collection of addresses.</param>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Performs missing.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="kind">The kind.</param>
        /// <returns>The computed result.</returns>
        public static NetworkInterfaceState Missing(string name, InterfaceKind kind)
        {
            return new NetworkInterfaceState
            {
                Name = name,
                Kind = kind,
                Exists = false
            };
        }

        /// <summary>
        /// Performs dummy.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="mtu">The mtu.</param>
        /// <param name="up">The up.</param>
        /// <param name="addresses">The addresses.</param>
        /// <param name="managed">The managed.</param>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Performs physical.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="mtu">The mtu.</param>
        /// <param name="up">The up.</param>
        /// <param name="addresses">The addresses.</param>
        /// <param name="managed">The managed.</param>
        /// <returns>The computed result.</returns>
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
