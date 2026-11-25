using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed class ProtocolRowViewModel
    {
        private readonly BirdProtocolRow _row;

        public ProtocolRowViewModel(BirdProtocolRow row)
        {
            ArgumentNullException.ThrowIfNull(row);
            _row = row;
        }

        public string Name => _row.Name;

        public string Proto => ValueOrDash(_row.Proto);

        public string Table => ValueOrDash(_row.Table);

        public string State => ValueOrDash(_row.State);

        public bool IsUp => string.Equals(_row.State, "up", StringComparison.OrdinalIgnoreCase);

        public bool IsPending => !IsUp && IsTransitionalState(_row.State);

        public bool IsDown => !IsUp && !IsPending;

        public string Since => ValueOrDash(_row.Since);

        public string Info => ValueOrDash(_row.Info);

        private static string ValueOrDash(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value;
        }

        private static bool IsTransitionalState(string? state)
        {
            return state is not null &&
                (state.Equals("start", StringComparison.OrdinalIgnoreCase) ||
                    state.Equals("connect", StringComparison.OrdinalIgnoreCase) ||
                    state.Equals("idle", StringComparison.OrdinalIgnoreCase) ||
                    state.Equals("open", StringComparison.OrdinalIgnoreCase));
        }
    }

    public sealed class HistoryRowViewModel
    {
        private readonly Action<long>? _openGeneration;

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

        public bool CanOpenGeneration => _openGeneration is not null && Generation > 0;

        public DateTimeOffset Timestamp { get; }

        public string TimeLabel => Timestamp.ToString("MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

        public string FullTimeLabel => Timestamp.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

        public string OperationId { get; }

        public string Actor { get; }

        public string Action { get; }

        public string Result { get; }

        public bool Succeeded => Result.Contains("succeeded", StringComparison.OrdinalIgnoreCase);

        public bool AwaitingConfirmation => Result.Contains("awaiting", StringComparison.OrdinalIgnoreCase);

        public bool Failed => !Succeeded && !AwaitingConfirmation;

        public string ResultLabel => Succeeded ? "成功" : AwaitingConfirmation ? "待确认" : "失败";

        public long Generation { get; }

        public string Summary { get; }

        public string GenerationLabel => Generation.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public string SummaryLabel => string.IsNullOrWhiteSpace(Summary) ? "—" : Summary;
    }

    /// <summary>One route table row from <c>/v1/bird/routes</c>.</summary>
    public sealed class RouteRowViewModel
    {
        private readonly BirdRouteRow _row;

        public RouteRowViewModel(BirdRouteRow row)
        {
            ArgumentNullException.ThrowIfNull(row);
            _row = row;
        }

        public string Prefix => _row.Prefix;

        public string Type => ValueOrDash(_row.Type);

        public string Since => ValueOrDash(_row.Since);

        public string Metric => ValueOrDash(_row.Metric);

        public string NextHop => ValueOrDash(_row.NextHop);

        public string AsPath => ValueOrDash(_row.AsPath);

        public string Communities => ValueOrDash(_row.Communities);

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
        public RawCommandOption(BirdCommandKind kind, string label, bool requiresArgument)
        {
            Kind = kind;
            Label = label;
            RequiresArgument = requiresArgument;
        }

        public BirdCommandKind Kind { get; }

        public string Label { get; }

        public bool RequiresArgument { get; }

        public override string ToString() => Label;
    }

    public static class RawCommandOptions
    {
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

        public static RawCommandOption Of(BirdCommandKind kind)
        {
            return All.First(option => option.Kind == kind);
        }
    }
}
