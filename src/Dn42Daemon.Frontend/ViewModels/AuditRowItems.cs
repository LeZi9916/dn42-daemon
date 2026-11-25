using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>One hash-chained audit entry from <c>/v1/audit</c>.</summary>
    public sealed class AuditRowViewModel
    {
        public AuditRowViewModel(AuditEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            Entry = entry;
        }

        public AuditEntry Entry { get; }

        public string TimeLabel => ViewModelFormat.Time(Entry.Timestamp, "MM-dd HH:mm:ss");

        public string FullTimeLabel => ViewModelFormat.Time(Entry.Timestamp);

        public string Actor => string.IsNullOrWhiteSpace(Entry.Actor) ? "—" : Entry.Actor;

        public string AuthMethod => string.IsNullOrWhiteSpace(Entry.AuthMethod) ? "—" : Entry.AuthMethod;

        public string Action => string.IsNullOrWhiteSpace(Entry.Action) ? "—" : Entry.Action;

        public string ResultLabel => Entry.Result switch
        {
            "succeeded" => "成功",
            "awaiting_confirmation" => "待确认",
            "rolled_back" => "已回滚",
            _ => string.IsNullOrWhiteSpace(Entry.Result) ? "—" : Entry.Result
        };

        public bool Succeeded => string.Equals(Entry.Result, "succeeded", StringComparison.OrdinalIgnoreCase);

        public bool AwaitingConfirmation => string.Equals(Entry.Result, "awaiting_confirmation", StringComparison.OrdinalIgnoreCase);

        public bool Failed => !Succeeded && !AwaitingConfirmation;

        public string GenerationLabel => Entry.TargetGeneration == 0
            ? Entry.BaseGeneration.ToString(CultureInfo.InvariantCulture)
            : $"{Entry.BaseGeneration.ToString(CultureInfo.InvariantCulture)} → {Entry.TargetGeneration.ToString(CultureInfo.InvariantCulture)}";

        public string ChangeLabel =>
            $"文件 {Entry.ChangedFiles.ToString(CultureInfo.InvariantCulture)} · 资源 {Entry.ChangedResources.ToString(CultureInfo.InvariantCulture)}";

        public string DurationLabel => Entry.DurationMilliseconds <= 0
            ? "—"
            : Entry.DurationMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms";

        public string HashLabel => ViewModelFormat.ShortHash(Entry.Hash, 12);

        public string FullHashLabel => string.IsNullOrWhiteSpace(Entry.Hash) ? "—" : Entry.Hash;

        public string OperationIdLabel => string.IsNullOrWhiteSpace(Entry.OperationId) ? "—" : Entry.OperationId;

        public string RequestId => Entry.RequestId;

        public string? ErrorCode => Entry.ErrorCode;
    }

    /// <summary>One stored generation from <c>/v1/generations/list</c>.</summary>
    public sealed class GenerationRowViewModel
    {
        public GenerationRowViewModel(GenerationSummary summary)
        {
            ArgumentNullException.ThrowIfNull(summary);
            Summary = summary;
        }

        public GenerationSummary Summary { get; }

        public long Generation => Summary.Generation;

        public string GenerationLabel => Summary.Generation.ToString(CultureInfo.InvariantCulture);

        public string CreatedLabel => ViewModelFormat.Time(Summary.CreatedAt);

        public string AgeLabel => ViewModelFormat.Ago(Summary.CreatedAt);

        public string Actor => string.IsNullOrWhiteSpace(Summary.Actor) ? "—" : Summary.Actor;

        public string BirdConfHashLabel => ViewModelFormat.ShortHash(Summary.BirdConfHash, 12);

        public string ContentLabel => $"块 {Summary.BlockCount.ToString(CultureInfo.InvariantCulture)} · 资产 {Summary.AssetCount.ToString(CultureInfo.InvariantCulture)}";

        public string GenerationIdLabel => ViewModelFormat.ShortHash(Summary.GenerationId, 16);
    }

    /// <summary>One block/asset blob fetched for a selected generation.</summary>
    public sealed class GenerationFileRowViewModel
    {
        public GenerationFileRowViewModel(string id, string kind, string content, string sha256)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            Id = id;
            KindLabel = kind;
            Content = content;
            Sha256Label = ViewModelFormat.ShortHash(sha256, 12);
        }

        public string Id { get; }

        public string KindLabel { get; }

        public string Content { get; }

        public string Sha256Label { get; }
    }
}
