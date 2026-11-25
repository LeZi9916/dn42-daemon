using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Represents the Bird command exception.
    /// </summary>
    public sealed class BirdCommandException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the BirdCommandException class.
        /// </summary>
        /// <param name="message">The message.</param>
        public BirdCommandException(string message)
            : base(message)
        {
        }
    }

    /// <summary>
    /// Represents the Bird status reader.
    /// </summary>
    public sealed class BirdStatusReader
    {
        /// <summary>
        /// Stores the  process runner.
        /// </summary>
        private readonly IProcessRunner _processRunner;
        /// <summary>
        /// Stores the  bird ctl binary.
        /// </summary>
        private readonly string _birdCtlBinary;
        /// <summary>
        /// Stores the  socket path.
        /// </summary>
        private readonly string? _socketPath;
        /// <summary>
        /// Stores the  timeout.
        /// </summary>
        private readonly TimeSpan _timeout;

        /// <summary>
        /// Initializes a new instance of the BirdStatusReader class.
        /// </summary>
        /// <param name="processRunner">The process runner.</param>
        /// <param name="birdCtlBinary">The bird ctl binary.</param>
        /// <param name="socketPath">The socket path.</param>
        /// <param name="timeout">The timeout.</param>
        public BirdStatusReader(
            IProcessRunner processRunner,
            string birdCtlBinary,
            string? socketPath,
            TimeSpan timeout)
        {
            _processRunner = processRunner;
            _birdCtlBinary = birdCtlBinary;
            _socketPath = socketPath;
            _timeout = timeout;
        }

        /// <summary>
        /// Reads the status.
        /// </summary>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        public async Task<BirdStatusResponse> ReadStatusAsync(CancellationToken cancellationToken)
        {
            var raw = await RunAsync(["show", "status"], cancellationToken).ConfigureAwait(false);
            var lines = SplitLines(raw);
            var version = lines.FirstOrDefault(static line => line.StartsWith("BIRD ", StringComparison.Ordinal)) ?? string.Empty;
            var routerId = FindValue(lines, "Router ID is ");
            var serverTime = FindValue(lines, "Current server time is ");
            var lastReconfiguration = FindValue(lines, "Last reconfiguration on ");
            var uptime = lines.FirstOrDefault(static line => line.Contains("up and running", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;

            return new BirdStatusResponse
            {
                Status = new BirdStatusSnapshot
                {
                    Version = version,
                    RouterId = routerId,
                    ServerTime = serverTime,
                    LastReconfiguration = lastReconfiguration,
                    Uptime = uptime,
                    Raw = raw
                }
            };
        }

        /// <summary>
        /// Reads the protocols.
        /// </summary>
        /// <param name="includeAll">The include all.</param>
        /// <param name="protocolName">The protocol name.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="BirdCommandException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public async Task<BirdProtocolsResponse> ReadProtocolsAsync(
            bool includeAll,
            string? protocolName,
            CancellationToken cancellationToken)
        {
            var arguments = new List<string> { "show", "protocols" };
            if (includeAll)
            {
                arguments.Add("all");
            }

            if (!string.IsNullOrWhiteSpace(protocolName))
            {
                if (!PathRules.IsValidBlockId(protocolName) && !PathRules.IsValidInterfaceName(protocolName))
                {
                    throw new BirdCommandException($"Invalid protocol name '{protocolName}'.");
                }

                arguments.Add(protocolName);
            }

            var raw = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
            return new BirdProtocolsResponse
            {
                Protocols = ParseProtocols(raw),
                Raw = raw
            };
        }

        /// <summary>
        /// Reads the routes.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="BirdCommandException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public async Task<BirdRoutesResponse> ReadRoutesAsync(
            BirdRoutesRequest request,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (string.IsNullOrWhiteSpace(request.Table) || !PathRules.IsValidBlockId(request.Table))
            {
                throw new BirdCommandException($"Invalid route table '{request.Table}'.");
            }

            var arguments = new List<string> { "show", "route", "table", request.Table };
            if (!string.IsNullOrWhiteSpace(request.Prefix))
            {
                if (!NetworkRules.TryParseCidr(request.Prefix, out _))
                {
                    throw new BirdCommandException($"Invalid route prefix '{request.Prefix}'.");
                }

                arguments.Add("for");
                arguments.Add(request.Prefix);
            }

            var raw = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
            var limit = Math.Clamp(request.Limit, 1, 1000);
            var parsed = ParseRoutes(raw, limit, out var truncated);
            return new BirdRoutesResponse
            {
                Routes = parsed,
                Raw = raw,
                Truncated = truncated
            };
        }

        /// <summary>
        /// Reads the raw.
        /// </summary>
        /// <param name="request">The request.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="BirdCommandException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public async Task<BirdRawResponse> ReadRawAsync(
            BirdRawRequest request,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);
            var arguments = request.Command switch
            {
                BirdCommandKind.Status => new List<string> { "show", "status" },
                BirdCommandKind.Protocols => ["show", "protocols"],
                BirdCommandKind.ProtocolsAll => ["show", "protocols", "all"],
                BirdCommandKind.ProtocolDetail => BuildProtocolDetail(request.Argument),
                BirdCommandKind.Routes => BuildTableCommand(request.Argument),
                BirdCommandKind.RouteFor => BuildRouteForCommand(request.Argument),
                BirdCommandKind.Interfaces => ["show", "interfaces"],
                BirdCommandKind.Memory => ["show", "memory"],
                _ => throw new BirdCommandException($"Unsupported Bird command '{request.Command}'.")
            };

            var raw = await RunAsync(arguments, cancellationToken).ConfigureAwait(false);
            return new BirdRawResponse
            {
                Command = request.Command.ToString(),
                Raw = raw,
                Truncated = raw.Length >= 1_000_000
            };
        }

        /// <summary>
        /// Runs the bird status reader.
        /// </summary>
        /// <param name="arguments">The arguments.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="BirdCommandException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private async Task<string> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            var effectiveArguments = new List<string>();
            if (!string.IsNullOrWhiteSpace(_socketPath))
            {
                effectiveArguments.Add("-s");
                effectiveArguments.Add(_socketPath);
            }

            effectiveArguments.AddRange(arguments);
            var result = await _processRunner.RunAsync(
                _birdCtlBinary,
                effectiveArguments,
                _timeout,
                null,
                cancellationToken).ConfigureAwait(false);

            if (result.TimedOut)
            {
                throw new BirdCommandException("birdc timed out.");
            }

            if (result.ExitCode != 0)
            {
                throw new BirdCommandException(
                    $"birdc failed (exit {result.ExitCode}): {result.StandardError}{result.StandardOutput}");
            }

            return result.StandardOutput;
        }

        /// <summary>
        /// Builds the protocol detail.
        /// </summary>
        /// <param name="protocolName">The protocol name.</param>
        /// <returns>The resulting collection.</returns>
        /// <exception cref="BirdCommandException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private static List<string> BuildProtocolDetail(string? protocolName)
        {
            if (string.IsNullOrWhiteSpace(protocolName) ||
                (!PathRules.IsValidBlockId(protocolName) && !PathRules.IsValidInterfaceName(protocolName)))
            {
                throw new BirdCommandException("A valid protocol name is required.");
            }

            return ["show", "protocols", "all", protocolName];
        }

        /// <summary>
        /// Builds the table command.
        /// </summary>
        /// <param name="table">The table.</param>
        /// <returns>The resulting collection.</returns>
        /// <exception cref="BirdCommandException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private static List<string> BuildTableCommand(string? table)
        {
            if (string.IsNullOrWhiteSpace(table) || !PathRules.IsValidBlockId(table))
            {
                throw new BirdCommandException("A valid route table name is required.");
            }

            return ["show", "route", "table", table];
        }

        /// <summary>
        /// Builds the route for command.
        /// </summary>
        /// <param name="prefix">The prefix.</param>
        /// <returns>The resulting collection.</returns>
        /// <exception cref="BirdCommandException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        private static List<string> BuildRouteForCommand(string? prefix)
        {
            if (string.IsNullOrWhiteSpace(prefix) || !NetworkRules.TryParseCidr(prefix, out _))
            {
                throw new BirdCommandException("A valid route prefix is required.");
            }

            return ["show", "route", "for", prefix];
        }

        /// <summary>
        /// Splits the lines.
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns>The result of the operation.</returns>
        private static string[] SplitLines(string text)
        {
            return text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        }

        /// <summary>
        /// Finds the value.
        /// </summary>
        /// <param name="lines">The lines.</param>
        /// <param name="prefix">The prefix.</param>
        /// <returns>The resulting string.</returns>
        private static string FindValue(IEnumerable<string> lines, string prefix)
        {
            var line = lines.FirstOrDefault(candidate => candidate.TrimStart().StartsWith(prefix, StringComparison.Ordinal));
            if (line is null)
            {
                return string.Empty;
            }

            return line.TrimStart()[prefix.Length..].Trim();
        }

        /// <summary>
        /// Parses the protocols.
        /// </summary>
        /// <param name="raw">The raw.</param>
        /// <returns>The resulting collection.</returns>
        private static List<BirdProtocolRow> ParseProtocols(string raw)
        {
            var rows = new List<BirdProtocolRow>();
            var started = false;
            foreach (var line in SplitLines(raw))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0)
                {
                    continue;
                }

                if (!started)
                {
                    if (trimmed.StartsWith("Name", StringComparison.Ordinal))
                    {
                        started = true;
                    }

                    continue;
                }

                if (trimmed.StartsWith("BIRD ", StringComparison.Ordinal) ||
                    trimmed.StartsWith("---", StringComparison.Ordinal))
                {
                    continue;
                }

                var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 4)
                {
                    continue;
                }

                rows.Add(new BirdProtocolRow
                {
                    Name = parts[0],
                    Proto = parts[1],
                    Table = parts[2],
                    State = parts[3],
                    Since = parts.Length > 5 ? parts[4] + " " + parts[5] : parts.Length > 4 ? parts[4] : string.Empty,
                    Info = parts.Length > 6 ? string.Join(' ', parts[6..]) : string.Empty
                });
            }

            return rows;
        }

        /// <summary>
        /// Parses the routes.
        /// </summary>
        /// <param name="raw">The raw.</param>
        /// <param name="limit">The limit.</param>
        /// <param name="truncated">The truncated.</param>
        /// <returns>The resulting collection.</returns>
        private static List<BirdRouteRow> ParseRoutes(string raw, int limit, out bool truncated)
        {
            var rows = new List<BirdRouteRow>();
            truncated = false;
            foreach (var line in SplitLines(raw))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 ||
                    trimmed.StartsWith("BIRD ", StringComparison.Ordinal) ||
                    trimmed.StartsWith("Table ", StringComparison.Ordinal) ||
                    trimmed.StartsWith("---", StringComparison.Ordinal))
                {
                    continue;
                }

                var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || !NetworkRules.TryParseCidr(parts[0], out _))
                {
                    continue;
                }

                if (rows.Count >= limit)
                {
                    truncated = true;
                    break;
                }

                rows.Add(new BirdRouteRow
                {
                    Prefix = parts[0],
                    Type = parts[1],
                    Since = parts.Length > 3 ? parts[2] + " " + parts[3] : string.Empty,
                    Metric = parts.Length > 4 ? parts[4] : string.Empty,
                    NextHop = parts.Length > 5 ? parts[5] : string.Empty,
                    AsPath = parts.Length > 6 ? parts[6] : string.Empty,
                    Communities = parts.Length > 7 ? string.Join(' ', parts[7..]) : string.Empty
                });
            }

            return rows;
        }
    }
}
