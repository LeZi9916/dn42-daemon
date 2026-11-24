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
        public HistoryRowViewModel(HistoryEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            Timestamp = entry.Timestamp.ToLocalTime();
            OperationId = entry.OperationId;
            Actor = entry.Actor;
            Action = entry.Action;
            Result = entry.Result;
            Generation = entry.Generation;
            Summary = entry.Summary;
        }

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
}
