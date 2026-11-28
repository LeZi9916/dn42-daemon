using Dn42Daemon.Contracts.Models;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// View model that manages protocol Row state and user interactions.
/// </summary>
public sealed class ProtocolRowViewModel
{
    /// <summary>
    /// Backing field that stores the row.
    /// </summary>
    private readonly BirdProtocolRow _row;

    /// <summary>
    /// Initializes a new instance of the ProtocolRowViewModel class.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public ProtocolRowViewModel(BirdProtocolRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        _row = row;
    }

    /// <summary>
    /// Gets or sets the name.
    /// </summary>
    public string Name => _row.Name;

    /// <summary>
    /// Gets or sets the proto.
    /// </summary>
    public string Proto => ValueOrDash(_row.Proto);

    /// <summary>
    /// Gets or sets the table.
    /// </summary>
    public string Table => ValueOrDash(_row.Table);

    /// <summary>
    /// Gets or sets the state.
    /// </summary>
    public string State => ValueOrDash(_row.State);

    /// <summary>
    /// Gets a value indicating whether up is active.
    /// </summary>
    public bool IsUp => string.Equals(_row.State, "up", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gets a value indicating whether pending is active.
    /// </summary>
    public bool IsPending => !IsUp && IsTransitionalState(_row.State);

    /// <summary>
    /// Gets a value indicating whether down is active.
    /// </summary>
    public bool IsDown => !IsUp && !IsPending;

    /// <summary>
    /// Gets or sets the since.
    /// </summary>
    public string Since => ValueOrDash(_row.Since);

    /// <summary>
    /// Gets or sets the info.
    /// </summary>
    public string Info => ValueOrDash(_row.Info);

    /// <summary>Gets the neighbor address reported by BIRD, including its IPv6 scope if present.</summary>
    public string NeighborAddress => ValueOrDash(_row.NeighborAddress);

    /// <summary>Gets the reported BGP neighbor ASN with the AS prefix.</summary>
    public string NeighborAsn => _row.NeighborAsn is { } asn ? $"AS{asn.ToString(CultureInfo.InvariantCulture)}" : "—";

    /// <summary>Gets whether the daemon provided a neighbor ASN.</summary>
    public bool HasNeighborAsn => _row.NeighborAsn.HasValue;

    /// <summary>Gets the BGP session state reported by BIRD.</summary>
    public string BgpState => ValueOrDash(_row.BgpState);

    /// <summary>
    /// Performs value Or Dash.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    /// <returns>The string.</returns>
    private static string ValueOrDash(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "—" : value;
    }

    /// <summary>
    /// Determines whether transitional State.
    /// </summary>
    /// <param name="state">The optional state.</param>
    /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
    private static bool IsTransitionalState(string? state)
    {
        return state is not null &&
            (state.Equals("start", StringComparison.OrdinalIgnoreCase) ||
                state.Equals("connect", StringComparison.OrdinalIgnoreCase) ||
                state.Equals("idle", StringComparison.OrdinalIgnoreCase) ||
                state.Equals("open", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>Presentation of the daemon's freshness report for one BIRD snapshot.</summary>
/// <param name="SampledAt">UTC collection time reported by the daemon.</param>
/// <param name="FreshnessText">The last reported freshness or current read failure.</param>
/// <param name="ShowWarning">Whether the page should emphasize the freshness state.</param>
public sealed record BirdSnapshotViewModel(DateTimeOffset? SampledAt, string FreshnessText, bool ShowWarning = false)
{
    /// <summary>Gets the initial presentation before a snapshot has been read.</summary>
    public static BirdSnapshotViewModel Empty { get; } = new(null, "尚未拉取");

    /// <summary>Gets the collection time in UTC with an explicit time zone.</summary>
    public string SampledAtText =>
        SampledAt?.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture) ?? "—";

    /// <summary>Creates the display for a successful snapshot read, including legacy daemon responses.</summary>
    /// <param name="sampledAt">UTC collection time, when the daemon provides it.</param>
    /// <param name="stale">Whether the daemon has failed to update the snapshot since it was collected.</param>
    /// <returns>The freshness display for the response.</returns>
    public static BirdSnapshotViewModel FromResponse(DateTimeOffset? sampledAt, bool? stale)
    {
        return stale switch
        {
            true => new BirdSnapshotViewModel(sampledAt, "已过时 · 最新采集失败", ShowWarning: true),
            false => new BirdSnapshotViewModel(sampledAt, "有效"),
            null => new BirdSnapshotViewModel(sampledAt, "新鲜度未知")
        };
    }
}

/// <summary>
/// View model that manages history Row state and user interactions.
/// </summary>
public sealed class HistoryRowViewModel
{
    /// <summary>
    /// Backing field that stores the open Generation.
    /// </summary>
    private readonly Action<long>? _openGeneration;

    /// <summary>
    /// Initializes a new instance of the HistoryRowViewModel class.
    /// </summary>
    /// <param name="entry">The entry.</param>
    /// <param name="openGeneration">The optional open Generation.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public HistoryRowViewModel(HistoryEntry entry, Action<long>? openGeneration = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        Timestamp = entry.Timestamp.ToLocalTime();
        OperationId = entry.OperationId;
        Actor = entry.Actor;
        Action = entry.Action;
        Result = entry.Result;
        Generation = entry.Generation;
        Summary = entry.Summary;
        _openGeneration = openGeneration;
        OpenGenerationCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(
            () => _openGeneration?.Invoke(Generation));
    }

    /// <summary>Jumps to the audit page with this generation preselected.</summary>
    public CommunityToolkit.Mvvm.Input.IRelayCommand OpenGenerationCommand { get; }

    /// <summary>
    /// Gets a value indicating whether open Generation is allowed.
    /// </summary>
    public bool CanOpenGeneration => _openGeneration is not null && Generation > 0;

    /// <summary>
    /// Gets or sets the timestamp.
    /// </summary>
    public DateTimeOffset Timestamp { get; }

    /// <summary>
    /// Gets or sets the time Label.
    /// </summary>
    public string TimeLabel => Timestamp.ToString("MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Gets or sets the full Time Label.
    /// </summary>
    public string FullTimeLabel => Timestamp.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Gets or sets the operation Id.
    /// </summary>
    public string OperationId { get; }

    /// <summary>
    /// Gets or sets the actor.
    /// </summary>
    public string Actor { get; }

    /// <summary>
    /// Gets or sets the action.
    /// </summary>
    public string Action { get; }

    /// <summary>
    /// Gets or sets the result.
    /// </summary>
    public string Result { get; }

    /// <summary>
    /// Gets or sets a value indicating whether succeeded.
    /// </summary>
    public bool Succeeded => Result.Contains("succeeded", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets a value indicating whether awaiting Confirmation.
    /// </summary>
    public bool AwaitingConfirmation => Result.Contains("awaiting", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets a value indicating whether failed.
    /// </summary>
    public bool Failed => !Succeeded && !AwaitingConfirmation;

    /// <summary>
    /// Gets or sets the result Label.
    /// </summary>
    public string ResultLabel => Succeeded ? "成功" : AwaitingConfirmation ? "待确认" : "失败";

    /// <summary>
    /// Gets or sets the generation.
    /// </summary>
    public long Generation { get; }

    /// <summary>
    /// Gets or sets the summary.
    /// </summary>
    public string Summary { get; }

    /// <summary>
    /// Gets or sets the generation Label.
    /// </summary>
    public string GenerationLabel => Generation.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Gets or sets the summary Label.
    /// </summary>
    public string SummaryLabel => string.IsNullOrWhiteSpace(Summary) ? "—" : Summary;
}

/// <summary>One route table row from <c>/v2/bird/routes</c>.</summary>
public sealed class RouteRowViewModel
{
    /// <summary>
    /// Backing field that stores the row.
    /// </summary>
    private readonly BirdRouteRow _row;

    /// <summary>
    /// Initializes a new instance of the RouteRowViewModel class.
    /// </summary>
    /// <param name="row">The row.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public RouteRowViewModel(BirdRouteRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        _row = row;
    }

    /// <summary>
    /// Gets or sets the prefix.
    /// </summary>
    public string Prefix => _row.Prefix;

    /// <summary>
    /// Gets or sets the type.
    /// </summary>
    public string Type => ValueOrDash(_row.Type);

    /// <summary>
    /// Gets or sets the since.
    /// </summary>
    public string Since => ValueOrDash(_row.Since);

    /// <summary>
    /// Gets or sets the metric.
    /// </summary>
    public string Metric => ValueOrDash(_row.Metric);

    /// <summary>
    /// Gets or sets the next Hop.
    /// </summary>
    public string NextHop => ValueOrDash(_row.NextHop);

    /// <summary>
    /// Gets or sets the as Path.
    /// </summary>
    public string AsPath => ValueOrDash(_row.AsPath);

    /// <summary>
    /// Gets or sets the communities.
    /// </summary>
    public string Communities => ValueOrDash(_row.Communities);

    /// <summary>
    /// Performs value Or Dash.
    /// </summary>
    /// <param name="value">The value to assign.</param>
    /// <returns>The string.</returns>
    private static string ValueOrDash(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? "—" : value;
    }
}

/// <summary>
/// One whitelisted read-only birdc command. The set mirrors the daemon's
/// <see cref="BirdCommandKind"/> enumeration; nothing here can mutate the node.
/// </summary>
public sealed class RawCommandOption
{
    /// <summary>
    /// Initializes a new instance of the RawCommandOption class.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="label">The label.</param>
    /// <param name="requiresArgument">Whether requires Argument should be applied.</param>
    public RawCommandOption(BirdCommandKind kind, string label, bool requiresArgument)
    {
        Kind = kind;
        Label = label;
        RequiresArgument = requiresArgument;
    }

    /// <summary>
    /// Gets or sets the kind.
    /// </summary>
    public BirdCommandKind Kind { get; }

    /// <summary>
    /// Gets the display label for this option.
    /// </summary>
    public string Label { get; }

    /// <summary>
    /// Gets or sets a value indicating whether requires Argument.
    /// </summary>
    public bool RequiresArgument { get; }

    /// <summary>
    /// Returns a string representation of the current object.
    /// </summary>
    /// <returns>A string representation of the current object.</returns>
    public override string ToString() => Label;
}

/// <summary>
/// Represents raw Command Options.
/// </summary>
public static class RawCommandOptions
{
    /// <summary>
    /// Gets all available options.
    /// </summary>
    public static IReadOnlyList<RawCommandOption> All { get; } =
    [
        new RawCommandOption(BirdCommandKind.Status, "show status", false),
        new RawCommandOption(BirdCommandKind.Protocols, "show protocols", false),
        new RawCommandOption(BirdCommandKind.ProtocolsAll, "show protocols all", false),
        new RawCommandOption(BirdCommandKind.ProtocolDetail, "show protocols all <name>", true),
        new RawCommandOption(BirdCommandKind.Routes, "show route table <table>", true),
        new RawCommandOption(BirdCommandKind.RouteFor, "show route for <prefix>", true),
        new RawCommandOption(BirdCommandKind.Interfaces, "show interfaces", false),
        new RawCommandOption(BirdCommandKind.Memory, "show memory", false)
    ];

    /// <summary>
    /// Performs of.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The raw Command Option.</returns>
    public static RawCommandOption Of(BirdCommandKind kind)
    {
        return All.First(option => option.Kind == kind);
    }
}
