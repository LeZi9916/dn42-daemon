using Dn42Daemon.Core.Process;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Provides the tunnel recorded command implementation used by tests.
    /// </summary>
    internal sealed class TunnelRecordedCommand
    {
        /// <summary>
        /// Initializes a new instance of the TunnelRecordedCommand class.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="workingDirectory">The working directory.</param>
        public TunnelRecordedCommand(string fileName, IReadOnlyList<string> arguments, string? workingDirectory)
        {
            FileName = fileName;
            Arguments = arguments;
            WorkingDirectory = workingDirectory;
        }

        /// <summary>
        /// Gets the file name.
        /// </summary>
        public string FileName { get; }

        /// <summary>
        /// Gets the arguments.
        /// </summary>
        public IReadOnlyList<string> Arguments { get; }

        /// <summary>
        /// Gets the working directory.
        /// </summary>
        public string? WorkingDirectory { get; }
    }

    /// <summary>
    /// Provides the tunnel fake process runner implementation used by tests.
    /// </summary>
    internal sealed class TunnelFakeProcessRunner : IProcessRunner
    {
        /// <summary>
        /// Stores the _commands value used by tests.
        /// </summary>
        private readonly List<TunnelRecordedCommand> _commands = [];

        /// <summary>
        /// Gets the commands.
        /// </summary>
        public IReadOnlyList<TunnelRecordedCommand> Commands => _commands;

        /// <summary>
        /// Gets or sets the handler.
        /// </summary>
        public Func<TunnelRecordedCommand, ProcessResult>? Handler { get; set; }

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
            var command = new TunnelRecordedCommand(fileName, [.. arguments], workingDirectory);
            _commands.Add(command);
            return Task.FromResult(Handler?.Invoke(command) ?? Ok());
        }

        /// <summary>
        /// Performs contains.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The collection of arguments.</param>
        /// <returns>True if the condition is satisfied; otherwise, false.</returns>
        public bool Contains(string fileName, params string[] arguments)
        {
            return _commands.Any(
                command => string.Equals(command.FileName, fileName, StringComparison.Ordinal) &&
                           command.Arguments.SequenceEqual(arguments, StringComparer.Ordinal));
        }

        /// <summary>
        /// Performs find.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="firstArgument">The first argument.</param>
        /// <returns>The computed result.</returns>
        public TunnelRecordedCommand Find(string fileName, string firstArgument)
        {
            return _commands.First(
                command => string.Equals(command.FileName, fileName, StringComparison.Ordinal) &&
                           command.Arguments.Count > 0 &&
                           string.Equals(command.Arguments[0], firstArgument, StringComparison.Ordinal));
        }

        /// <summary>
        /// Performs any argument contains.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>True if the condition is satisfied; otherwise, false.</returns>
        public bool AnyArgumentContains(string value)
        {
            return _commands.Any(
                command => command.Arguments.Any(argument => argument.Contains(value, StringComparison.Ordinal)));
        }

        /// <summary>
        /// Performs reset.
        /// </summary>
        public void Reset()
        {
            _commands.Clear();
        }

        /// <summary>
        /// Performs ok.
        /// </summary>
        /// <param name="stdout">The stdout.</param>
        /// <returns>The computed result.</returns>
        public static ProcessResult Ok(string stdout = "")
        {
            return new ProcessResult
            {
                ExitCode = 0,
                StandardOutput = stdout
            };
        }

        /// <summary>
        /// Performs fail.
        /// </summary>
        /// <param name="exitCode">The exit code.</param>
        /// <param name="stderr">The stderr.</param>
        /// <returns>The computed result.</returns>
        public static ProcessResult Fail(int exitCode = 1, string stderr = "failed")
        {
            return new ProcessResult
            {
                ExitCode = exitCode,
                StandardError = stderr
            };
        }

        /// <summary>
        /// Performs key.
        /// </summary>
        /// <param name="seed">The seed.</param>
        /// <returns>The resulting string.</returns>
        public static string Key(byte seed)
        {
            var bytes = new byte[32];
            Array.Fill(bytes, seed);
            return Convert.ToBase64String(bytes);
        }

        /// <summary>
        /// Performs link json.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="infoKind">The info kind.</param>
        /// <param name="mtu">The mtu.</param>
        /// <param name="up">The up.</param>
        /// <returns>The resulting string.</returns>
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

        /// <summary>
        /// Performs address json.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="addresses">The collection of addresses.</param>
        /// <returns>The resulting string.</returns>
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

        /// <summary>
        /// Performs wire guard dump.
        /// </summary>
        /// <param name="privateKey">The private key.</param>
        /// <param name="publicKey">The public key.</param>
        /// <param name="listenPort">The listen port.</param>
        /// <param name="peers">The collection of peers.</param>
        /// <returns>The resulting string.</returns>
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

        /// <summary>
        /// Performs wire guard peer dump.
        /// </summary>
        /// <param name="publicKey">The public key.</param>
        /// <param name="endpoint">The endpoint.</param>
        /// <param name="allowedIps">The allowed ips.</param>
        /// <param name="handshakeSeconds">The handshake seconds.</param>
        /// <param name="receivedBytes">The received bytes.</param>
        /// <param name="sentBytes">The sent bytes.</param>
        /// <param name="keepalive">The keepalive.</param>
        /// <returns>The resulting string.</returns>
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
