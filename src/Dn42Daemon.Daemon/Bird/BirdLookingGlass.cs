using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using Microsoft.Extensions.Logging;
using System.Text;

namespace Dn42Daemon.Daemon.Bird;

/// <summary>Provides a periodic BIRD snapshot and an independent session for live read-only queries.</summary>
public sealed partial class BirdLookingGlass : IAsyncDisposable
{
    /// <summary>Maximum age of a snapshot served by the management API.</summary>
    private static readonly TimeSpan s_maxSnapshotAge = TimeSpan.FromMinutes(5);

    /// <summary>Maximum duration of a batch or a live query, including its handshake.</summary>
    private static readonly TimeSpan s_queryTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Connection used only by the periodic collector.</summary>
    private readonly BirdCliSession _collector;

    /// <summary>Connection used only by live management queries.</summary>
    private readonly BirdCliSession _live;

    /// <summary>Guards the single live session without queuing excess requests.</summary>
    private readonly SemaphoreSlim _liveGate = new(1);

    /// <summary>Stops the periodic collector and any in-flight live query during shutdown.</summary>
    private readonly CancellationTokenSource _shutdown = new();

    /// <summary>Clock used for deadlines, scheduling and snapshot age.</summary>
    private readonly TimeProvider _clock;

    /// <summary>Time between scheduled refresh ticks.</summary>
    private readonly TimeSpan _interval;

    /// <summary>Logger for availability and collection outcomes.</summary>
    private readonly ILogger<BirdLookingGlass> _logger;

    /// <summary>Latest complete sample and its refresh status, published together.</summary>
    private SnapshotState? _snapshot;

    /// <summary>Background loop, once started.</summary>
    private Task? _loop;

    /// <summary>Initializes the Looking Glass service for one node.</summary>
    /// <param name="options">Configured BIRD socket and refresh interval.</param>
    /// <param name="logger">Logger for collection outcomes.</param>
    /// <param name="timeProvider">Optional source of time for deadlines and sampling.</param>
    /// <exception cref="ArgumentNullException">A required dependency is null.</exception>
    /// <exception cref="ArgumentException">The BIRD socket path is invalid.</exception>
    public BirdLookingGlass(BirdOptions options, ILogger<BirdLookingGlass> logger, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _clock = timeProvider ?? TimeProvider.System;
        _logger = logger;
        _interval = TimeSpan.FromSeconds(options.QueryRefreshSeconds);
        _collector = new BirdCliSession(options.QuerySocketPath);
        _live = new BirdCliSession(options.QuerySocketPath);
    }

    /// <summary>Starts a first collection immediately and schedules subsequent refreshes.</summary>
    public void Start()
    {
        _loop ??= RunAsync(_shutdown.Token);
    }

    /// <summary>Reads the router status from the current sample.</summary>
    /// <param name="includeDetails">Whether the caller accepts new snapshot fields.</param>
    /// <returns>The sampled router status and optional freshness metadata.</returns>
    /// <exception cref="BirdCommandException">No unexpired sample is available.</exception>
    internal BirdStatusResponse ReadStatus(bool includeDetails)
    {
        var snapshot = GetSnapshot();
        return new BirdStatusResponse
        {
            Status = snapshot.Sample.Status,
            SampledAt = includeDetails ? snapshot.Sample.SampledAt : null,
            Stale = includeDetails ? snapshot.Stale : null
        };
    }

    /// <summary>Reads protocol information from the current sample.</summary>
    /// <param name="request">Selection of a specific protocol and verbose output.</param>
    /// <param name="includeDetails">Whether the caller accepts structured BGP and freshness fields.</param>
    /// <returns>The selected protocol rows and display text.</returns>
    /// <exception cref="BirdCommandException">No unexpired sample or matching protocol is available, or the name is invalid.</exception>
    internal BirdProtocolsResponse ReadProtocols(BirdProtocolsRequest request, bool includeDetails)
    {
        var name = string.IsNullOrWhiteSpace(request.ProtocolName) ? null : ValidateName(request.ProtocolName, protocol: true);
        var snapshot = GetSnapshot();
        var table = snapshot.Sample.Protocols;
        var raw = new StringBuilder();
        var protocols = new List<BirdProtocolRow>();
        if (table.Heading.Length > 0)
        {
            raw.Append(table.Heading).Append('\n');
        }

        foreach (var protocol in table.Protocols)
        {
            if (name is not null && !string.Equals(name, protocol.Name, StringComparison.Ordinal))
            {
                continue;
            }

            protocols.Add(protocol.ToRow(includeDetails && request.IncludeAll));
            raw.Append(protocol.Summary).Append('\n');
            if (request.IncludeAll)
            {
                foreach (var detail in protocol.Details)
                {
                    raw.Append(detail.Text).Append('\n');
                }
            }
        }

        if (name is not null && protocols.Count == 0)
        {
            throw new BirdCommandException("The requested BIRD protocol was not found.");
        }

        return new BirdProtocolsResponse
        {
            Protocols = protocols,
            Raw = raw.ToString(),
            SampledAt = includeDetails ? snapshot.Sample.SampledAt : null,
            Stale = includeDetails ? snapshot.Stale : null
        };
    }

    /// <summary>Runs a realtime query for one BIRD routing table.</summary>
    /// <param name="request">The selected table, optional destination prefix and row limit.</param>
    /// <param name="cancellationToken">Cancellation of the current management request.</param>
    /// <returns>The complete routes and their printable output up to the requested limit.</returns>
    /// <exception cref="BirdCommandException">BIRD is unavailable, or a query argument is invalid.</exception>
    /// <exception cref="BirdQueryBusyException">Another realtime query already owns the session.</exception>
    /// <exception cref="OperationCanceledException">The request or service is shutting down.</exception>
    internal async Task<BirdRoutesResponse> ReadRoutesAsync(BirdRoutesRequest request, CancellationToken cancellationToken)
    {
        var table = ValidateName(request.Table, protocol: false);
        var command = $"show route table '{table}'";
        if (!string.IsNullOrWhiteSpace(request.Prefix))
        {
            command += $" for {ValidatePrefix(request.Prefix)}";
        }

        var limit = Math.Clamp(request.Limit, 1, 1000);
        var reply = await QueryLiveAsync(command + " all", limit, cancellationToken).ConfigureAwait(false);
        return new BirdRoutesResponse
        {
            Routes = BirdOutput.ParseRoutes(reply),
            Raw = BirdOutput.FormatRaw(reply),
            Truncated = reply.Truncated
        };
    }

    /// <summary>Reads the display output of a pre-defined BIRD command.</summary>
    /// <param name="request">The selected query kind and any query argument.</param>
    /// <param name="includeDetails">Whether the caller accepts snapshot metadata where applicable.</param>
    /// <param name="cancellationToken">Cancellation of the current management request.</param>
    /// <returns>Text from the snapshot or the live session, according to the command.</returns>
    /// <exception cref="BirdCommandException">BIRD data is unavailable, or a query argument is invalid.</exception>
    /// <exception cref="BirdQueryBusyException">Another realtime query already owns the session.</exception>
    /// <exception cref="OperationCanceledException">The request or service is shutting down.</exception>
    internal async Task<BirdRawResponse> ReadRawAsync(
        BirdRawRequest request, bool includeDetails, CancellationToken cancellationToken)
    {
        var name = request.Command.ToString();
        if (request.Command == BirdCommandKind.Status)
        {
            var response = ReadStatus(includeDetails);
            return new BirdRawResponse
            {
                Command = name,
                Raw = response.Status.Raw,
                SampledAt = response.SampledAt,
                Stale = response.Stale
            };
        }

        if (request.Command is BirdCommandKind.Protocols or BirdCommandKind.ProtocolsAll or BirdCommandKind.ProtocolDetail)
        {
            var response = ReadProtocols(new BirdProtocolsRequest
            {
                IncludeAll = request.Command != BirdCommandKind.Protocols,
                ProtocolName = request.Command == BirdCommandKind.ProtocolDetail
                    ? ValidateName(request.Argument, protocol: true)
                    : null
            }, includeDetails);
            return new BirdRawResponse
            {
                Command = name,
                Raw = response.Raw,
                SampledAt = response.SampledAt,
                Stale = response.Stale
            };
        }

        var command = request.Command switch
        {
            BirdCommandKind.Routes => $"show route table '{ValidateName(request.Argument, protocol: false)}'",
            BirdCommandKind.RouteFor => $"show route for {ValidatePrefix(request.Argument)}",
            BirdCommandKind.Interfaces => "show interfaces",
            BirdCommandKind.Memory => "show memory",
            _ => throw new BirdCommandException("The requested BIRD command is unsupported.")
        };
        int? routeLimit = request.Command is BirdCommandKind.Routes or BirdCommandKind.RouteFor ? int.MaxValue : null;
        var reply = await QueryLiveAsync(command, routeLimit, cancellationToken).ConfigureAwait(false);
        return new BirdRawResponse { Command = name, Raw = BirdOutput.FormatRaw(reply), Truncated = reply.Truncated };
    }

    /// <summary>Runs one collection without publishing partially refreshed data.</summary>
    /// <param name="cancellationToken">Cancellation of the collector lifetime.</param>
    /// <returns>A task that completes after the snapshot has been updated or marked stale.</returns>
    /// <exception cref="OperationCanceledException">The collector is shutting down.</exception>
    internal async Task RefreshAsync(CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(s_queryTimeout, _clock);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var status = await _collector.QueryAsync("show status", deadline.Token).ConfigureAwait(false);
            if (status.Truncated || status.Code != 13)
            {
                throw new BirdCommandException("BIRD returned an incomplete status report.");
            }

            var parsedStatus = BirdOutput.ParseStatus(status);
            var protocols = await _collector.QueryAsync("show protocols all", deadline.Token).ConfigureAwait(false);
            if (protocols.Truncated || protocols.Code is not (0 or 8003))
            {
                throw new BirdCommandException("BIRD returned an incomplete protocol list.");
            }

            var sample = new Sample(
                parsedStatus, BirdOutput.ParseProtocols(protocols), _clock.GetUtcNow(), _clock.GetTimestamp());
            var previous = Interlocked.Exchange(ref _snapshot, new SnapshotState(sample, Stale: false));
            if (previous is null || previous.Stale)
            {
                LogAvailable(_logger);
            }

            LogRefreshed(_logger, sample.Protocols.Protocols.Count);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            RecordFailure("The BIRD collection deadline elapsed.");
        }
        catch (BirdCommandException exception)
        {
            RecordFailure(exception.Message);
        }
    }

    /// <summary>Records a refresh failure and serves the previous sample for the rest of its lifetime.</summary>
    /// <param name="reason">A fixed diagnostic message that contains no raw BIRD output.</param>
    private void RecordFailure(string reason)
    {
        _collector.Dispose();
        var previous = Volatile.Read(ref _snapshot);
        if (previous is not null)
        {
            Volatile.Write(ref _snapshot, previous with { Stale = true });
            _ = IsExpired(previous.Sample);
        }

        LogRefreshFailed(_logger, reason);
    }

    /// <summary>Runs the collector serially, starting before the first timer tick.</summary>
    /// <param name="cancellationToken">Cancellation of the collector lifetime.</param>
    /// <returns>A task that completes when the collector stops.</returns>
    private async Task RunAsync(CancellationToken cancellationToken)
    {
        using var timer = new PeriodicTimer(_interval, _clock);
        try
        {
            do
            {
                await RefreshAsync(cancellationToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Reads the atomically published snapshot and enforces its maximum age.</summary>
    /// <returns>The current snapshot state.</returns>
    /// <exception cref="BirdCommandException">There is no sample or its age exceeds the retention period.</exception>
    private SnapshotState GetSnapshot()
    {
        var snapshot = Volatile.Read(ref _snapshot);
        if (snapshot is null || IsExpired(snapshot.Sample))
        {
            throw new BirdCommandException("No current BIRD snapshot is available.");
        }

        return snapshot;
    }

    /// <summary>Checks sample age using the monotonic clock and logs the first expiry observation.</summary>
    /// <param name="sample">The most recently collected data.</param>
    /// <returns>Whether the sample exceeds the maximum age.</returns>
    private bool IsExpired(Sample sample)
    {
        if (_clock.GetElapsedTime(sample.Timestamp) <= s_maxSnapshotAge)
        {
            return false;
        }

        if (sample.MarkExpired())
        {
            LogExpired(_logger);
        }

        return true;
    }

    /// <summary>Runs one live query within the independent session and deadline.</summary>
    /// <param name="command">A fixed command assembled with validated arguments.</param>
    /// <param name="routeLimit">Maximum complete route records, or null for a non-route query.</param>
    /// <param name="cancellationToken">Cancellation of the management request.</param>
    /// <returns>A complete or intentionally truncated reply.</returns>
    /// <exception cref="BirdCommandException">The request timed out, was rejected by BIRD, or cannot reach BIRD.</exception>
    /// <exception cref="BirdQueryBusyException">The live query slot is in use.</exception>
    /// <exception cref="OperationCanceledException">The request or service is shutting down.</exception>
    private async Task<BirdCliReply> QueryLiveAsync(
        string command, int? routeLimit, CancellationToken cancellationToken)
    {
        if (!_liveGate.Wait(0, cancellationToken))
        {
            throw new BirdQueryBusyException();
        }

        try
        {
            using var timeout = new CancellationTokenSource(s_queryTimeout, _clock);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token, timeout.Token);
            var reply = await _live.QueryAsync(command, deadline.Token, routeLimit).ConfigureAwait(false);
            // Route-not-found is a valid answer to a destination lookup.
            if (reply.Code != 0 && !(routeLimit.HasValue && reply.Code == 8001))
            {
                if (reply.Code is 8000 or 8004)
                {
                    _live.Dispose();
                }

                throw new BirdCommandException($"BIRD rejected the read-only query (reply {reply.Code}).");
            }

            return reply;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && !_shutdown.IsCancellationRequested)
        {
            throw new BirdCommandException("The BIRD query deadline elapsed.");
        }
        finally
        {
            _liveGate.Release();
        }
    }

    /// <summary>Validates names before they are used as exact BIRD symbols or cache keys.</summary>
    /// <param name="value">The supplied table or protocol name.</param>
    /// <param name="protocol">Whether to accept legacy protocol names with uppercase letters.</param>
    /// <returns>The validated, unquoted name.</returns>
    /// <exception cref="BirdCommandException">The name is empty or contains unsupported characters.</exception>
    private static string ValidateName(string? value, bool protocol)
    {
        if (value is null || value.Any(char.IsControl) ||
            (!PathRules.IsValidBlockId(value) && !(protocol && PathRules.IsValidInterfaceName(value))))
        {
            throw new BirdCommandException(protocol ? "A valid BIRD protocol name is required." : "A valid BIRD routing table name is required.");
        }

        return value;
    }

    /// <summary>Validates and canonicalizes an IPv4 or IPv6 query prefix.</summary>
    /// <param name="value">The supplied CIDR text.</param>
    /// <returns>The canonical prefix to send to BIRD.</returns>
    /// <exception cref="BirdCommandException">The query argument is not a CIDR prefix.</exception>
    private static string ValidatePrefix(string? value)
    {
        if (!NetworkRules.TryParseCidr(value, out var prefix))
        {
            throw new BirdCommandException("A valid IPv4 or IPv6 CIDR prefix is required.");
        }

        return prefix.ToString();
    }

    /// <summary>Stops collection and queries and releases their connections.</summary>
    /// <returns>A task that completes after the sessions are closed.</returns>
    public async ValueTask DisposeAsync()
    {
        await _shutdown.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            await _loop.ConfigureAwait(false);
        }

        await _liveGate.WaitAsync().ConfigureAwait(false);
        _collector.Dispose();
        _live.Dispose();
        _liveGate.Dispose();
        _shutdown.Dispose();
    }

    /// <summary>Logs first availability or recovery of the BIRD snapshot.</summary>
    /// <param name="logger">The service logger.</param>
    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "BIRD runtime snapshot is available.")]
    private static partial void LogAvailable(ILogger logger);

    /// <summary>Logs a successful refresh at debug level.</summary>
    /// <param name="logger">The service logger.</param>
    /// <param name="count">Number of observed protocols.</param>
    [LoggerMessage(EventId = 2, Level = LogLevel.Debug, Message = "Refreshed BIRD runtime snapshot ({Count} protocols).")]
    private static partial void LogRefreshed(ILogger logger, int count);

    /// <summary>Logs a failure to refresh the BIRD snapshot.</summary>
    /// <param name="logger">The service logger.</param>
    /// <param name="reason">The fixed diagnostic reason.</param>
    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "BIRD runtime snapshot refresh failed. {Reason}")]
    private static partial void LogRefreshFailed(ILogger logger, string reason);

    /// <summary>Logs that the last available snapshot can no longer be served.</summary>
    /// <param name="logger">The service logger.</param>
    [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "The last BIRD runtime snapshot has expired.")]
    private static partial void LogExpired(ILogger logger);

    /// <summary>One complete batch, including its time and expiry logging state.</summary>
    /// <param name="Status">The captured BIRD status.</param>
    /// <param name="Protocols">The captured protocol table.</param>
    /// <param name="SampledAt">UTC completion time.</param>
    /// <param name="Timestamp">Monotonic clock reading at completion.</param>
    private sealed record Sample(BirdStatusSnapshot Status, BirdProtocolTable Protocols, DateTimeOffset SampledAt, long Timestamp)
    {
        /// <summary>Indicates whether an expiry was already observed for this sample.</summary>
        private int _expired;

        /// <summary>Marks the first observation of expiry across concurrent requests.</summary>
        /// <returns>Whether this call was first to observe the expiry.</returns>
        public bool MarkExpired()
        {
            return Interlocked.Exchange(ref _expired, 1) == 0;
        }
    }

    /// <summary>Atomically published sample and refresh health.</summary>
    /// <param name="Sample">The last successful collection.</param>
    /// <param name="Stale">Whether a subsequent collection has failed.</param>
    private sealed record SnapshotState(Sample Sample, bool Stale);
}

/// <summary>Indicates that a live BIRD query is already running.</summary>
internal sealed class BirdQueryBusyException : Exception
{
    /// <summary>Initializes the busy failure with the management API's fixed diagnostic.</summary>
    public BirdQueryBusyException()
        : base("Another realtime BIRD query is in progress.")
    {
    }
}
