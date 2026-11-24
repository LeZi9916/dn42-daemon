using Dn42Daemon.Core.Process;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Core.Tests
{
    internal sealed class TunnelRecordedCommand
    {
        public TunnelRecordedCommand(string fileName, IReadOnlyList<string> arguments, string? workingDirectory)
        {
            FileName = fileName;
            Arguments = arguments;
            WorkingDirectory = workingDirectory;
        }

        public string FileName { get; }

        public IReadOnlyList<string> Arguments { get; }

        public string? WorkingDirectory { get; }
    }

    internal sealed class TunnelFakeProcessRunner : IProcessRunner
    {
        private readonly List<TunnelRecordedCommand> _commands = [];

        public IReadOnlyList<TunnelRecordedCommand> Commands => _commands;

        public Func<TunnelRecordedCommand, ProcessResult>? Handler { get; set; }

        public Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            var command = new TunnelRecordedCommand(fileName, [.. arguments], workingDirectory);
            _commands.Add(command);
            return Task.FromResult(Handler?.Invoke(command) ?? Ok());
        }

        public bool Contains(string fileName, params string[] arguments)
        {
            return _commands.Any(
                command => string.Equals(command.FileName, fileName, StringComparison.Ordinal) &&
                           command.Arguments.SequenceEqual(arguments, StringComparer.Ordinal));
        }

        public TunnelRecordedCommand Find(string fileName, string firstArgument)
        {
            return _commands.First(
                command => string.Equals(command.FileName, fileName, StringComparison.Ordinal) &&
                           command.Arguments.Count > 0 &&
                           string.Equals(command.Arguments[0], firstArgument, StringComparison.Ordinal));
        }

        public bool AnyArgumentContains(string value)
        {
            return _commands.Any(
                command => command.Arguments.Any(argument => argument.Contains(value, StringComparison.Ordinal)));
        }

        public void Reset()
        {
            _commands.Clear();
        }

        public static ProcessResult Ok(string stdout = "")
        {
            return new ProcessResult
            {
                ExitCode = 0,
                StandardOutput = stdout
            };
        }

        public static ProcessResult Fail(int exitCode = 1, string stderr = "failed")
        {
            return new ProcessResult
            {
                ExitCode = exitCode,
                StandardError = stderr
            };
        }

        public static string Key(byte seed)
        {
            var bytes = new byte[32];
            Array.Fill(bytes, seed);
            return Convert.ToBase64String(bytes);
        }

        public static string LinkJson(string name, string infoKind, int mtu, bool up)
        {
            var flags = up
                ? "[\"BROADCAST\",\"MULTICAST\",\"UP\",\"LOWER_UP\"]"
                : "[\"BROADCAST\",\"MULTICAST\"]";
            return string.Concat(
                "[{\"ifname\":\"",
                name,
                "\",\"mtu\":",
                mtu.ToString(CultureInfo.InvariantCulture),
                ",\"flags\":",
                flags,
                ",\"linkinfo\":{\"info_kind\":\"",
                infoKind,
                "\"}}]");
        }

        public static string AddressJson(
            string name,
            params (string Address, int PrefixLength, string Scope)[] addresses)
        {
            var builder = new StringBuilder();
            builder.Append("[{\"ifname\":\"").Append(name).Append("\",\"addr_info\":[");
            for (var index = 0; index < addresses.Length; index++)
            {
                if (index > 0)
                {
                    builder.Append(',');
                }

                var address = addresses[index];
                var family = address.Address.Contains(':', StringComparison.Ordinal) ? "inet6" : "inet";
                builder.Append("{\"family\":\"")
                    .Append(family)
                    .Append("\",\"local\":\"")
                    .Append(address.Address)
                    .Append("\",\"prefixlen\":")
                    .Append(address.PrefixLength.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"scope\":\"")
                    .Append(address.Scope)
                    .Append("\"}");
            }

            builder.Append("]}]");
            return builder.ToString();
        }

        public static string WireGuardDump(
            string privateKey,
            string publicKey,
            int listenPort,
            params string[] peers)
        {
            var builder = new StringBuilder();
            builder.Append(privateKey)
                .Append('\t')
                .Append(publicKey)
                .Append('\t')
                .Append(listenPort.ToString(CultureInfo.InvariantCulture))
                .Append("\t off\n");
            foreach (var peer in peers)
            {
                builder.Append(peer).Append('\n');
            }

            return builder.ToString();
        }

        public static string WireGuardPeerDump(
            string publicKey,
            string endpoint,
            string allowedIps,
            long handshakeSeconds,
            long receivedBytes,
            long sentBytes,
            int keepalive = 25)
        {
            return string.Concat(
                publicKey,
                "\t(none)\t",
                endpoint,
                "\t",
                allowedIps,
                "\t",
                handshakeSeconds.ToString(CultureInfo.InvariantCulture),
                "\t",
                receivedBytes.ToString(CultureInfo.InvariantCulture),
                "\t",
                sentBytes.ToString(CultureInfo.InvariantCulture),
                "\t",
                keepalive.ToString(CultureInfo.InvariantCulture),
                "\t");
        }
    }
}
