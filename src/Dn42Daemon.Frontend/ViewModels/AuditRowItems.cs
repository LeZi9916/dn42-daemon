using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>One hash-chained audit entry from <c>/v1/audit</c>.</summary>
    public sealed class AuditRowViewModel
    {
        /// <summary>
        /// Initializes a new instance of the AuditRowViewModel class.
        /// </summary>
        /// <param name="entry">The entry.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public AuditRowViewModel(AuditEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            Entry = entry;
        }

        /// <summary>
        /// Gets or sets the entry.
        /// </summary>
        public AuditEntry Entry { get; }

        /// <summary>
        /// Gets or sets the time Label.
        /// </summary>
        public string TimeLabel => ViewModelFormat.Time(Entry.Timestamp, "MM-dd HH:mm:ss");

        /// <summary>
        /// Gets or sets the full Time Label.
        /// </summary>
        public string FullTimeLabel => ViewModelFormat.Time(Entry.Timestamp);

        /// <summary>
        /// Gets or sets the actor.
        /// </summary>
        public string Actor => string.IsNullOrWhiteSpace(Entry.Actor) ? "—" : Entry.Actor;

        /// <summary>
        /// Gets or sets the auth Method.
        /// </summary>
        public string AuthMethod => string.IsNullOrWhiteSpace(Entry.AuthMethod) ? "—" : Entry.AuthMethod;

        /// <summary>
        /// Gets or sets the action.
        /// </summary>
        public string Action => string.IsNullOrWhiteSpace(Entry.Action) ? "—" : Entry.Action;

        /// <summary>
        /// Gets or sets the result Label.
        /// </summary>
        public string ResultLabel => Entry.Result switch
        {
            "succeeded" => "成功",
            "awaiting_confirmation" => "待确认",
            "rolled_back" => "已回滚",
            _ => string.IsNullOrWhiteSpace(Entry.Result) ? "—" : Entry.Result
        };

        /// <summary>
        /// Gets or sets a value indicating whether succeeded.
        /// </summary>
        public bool Succeeded => string.Equals(Entry.Result, "succeeded", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Gets or sets a value indicating whether awaiting Confirmation.
        /// </summary>
        public bool AwaitingConfirmation => string.Equals(Entry.Result, "awaiting_confirmation", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Gets or sets a value indicating whether failed.
        /// </summary>
        public bool Failed => !Succeeded && !AwaitingConfirmation;

        /// <summary>
        /// Gets or sets the generation Label.
        /// </summary>
        public string GenerationLabel => Entry.TargetGeneration == 0
            ? Entry.BaseGeneration.ToString(CultureInfo.InvariantCulture)
            : $"{Entry.BaseGeneration.ToString(CultureInfo.InvariantCulture)} → {Entry.TargetGeneration.ToString(CultureInfo.InvariantCulture)}";

        /// <summary>
        /// Gets or sets the change Label.
        /// </summary>
        public string ChangeLabel =>
            $"文件 {Entry.ChangedFiles.ToString(CultureInfo.InvariantCulture)} · 资源 {Entry.ChangedResources.ToString(CultureInfo.InvariantCulture)}";

        /// <summary>
        /// Gets or sets the duration Label.
        /// </summary>
        public string DurationLabel => Entry.DurationMilliseconds <= 0
            ? "—"
            : Entry.DurationMilliseconds.ToString(CultureInfo.InvariantCulture) + " ms";

        /// <summary>
        /// Gets a value indicating whether h Label is available.
        /// </summary>
        public string HashLabel => ViewModelFormat.ShortHash(Entry.Hash, 12);

        /// <summary>
        /// Gets or sets the full Hash Label.
        /// </summary>
        public string FullHashLabel => string.IsNullOrWhiteSpace(Entry.Hash) ? "—" : Entry.Hash;

        /// <summary>
        /// Gets or sets the operation Id Label.
        /// </summary>
        public string OperationIdLabel => string.IsNullOrWhiteSpace(Entry.OperationId) ? "—" : Entry.OperationId;

        /// <summary>
        /// Gets or sets the request Id.
        /// </summary>
        public string RequestId => Entry.RequestId;

        /// <summary>
        /// Gets or sets the error Code.
        /// </summary>
        public string? ErrorCode => Entry.ErrorCode;
    }

    /// <summary>One stored generation from <c>/v1/generations/list</c>.</summary>
    public sealed class GenerationRowViewModel
    {
        /// <summary>
        /// Initializes a new instance of the GenerationRowViewModel class.
        /// </summary>
        /// <param name="summary">The summary.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public GenerationRowViewModel(GenerationSummary summary)
        {
            ArgumentNullException.ThrowIfNull(summary);
            Summary = summary;
        }

        /// <summary>
        /// Gets or sets the summary.
        /// </summary>
        public GenerationSummary Summary { get; }

        /// <summary>
        /// Gets or sets the generation.
        /// </summary>
        public long Generation => Summary.Generation;

        /// <summary>
        /// Gets or sets the generation Label.
        /// </summary>
        public string GenerationLabel => Summary.Generation.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// Gets or sets the created Label.
        /// </summary>
        public string CreatedLabel => ViewModelFormat.Time(Summary.CreatedAt);

        /// <summary>
        /// Gets or sets the age Label.
        /// </summary>
        public string AgeLabel => ViewModelFormat.Ago(Summary.CreatedAt);

        /// <summary>
        /// Gets or sets the actor.
        /// </summary>
        public string Actor => string.IsNullOrWhiteSpace(Summary.Actor) ? "—" : Summary.Actor;

        /// <summary>
        /// Gets or sets the bird Conf Hash Label.
        /// </summary>
        public string BirdConfHashLabel => ViewModelFormat.ShortHash(Summary.BirdConfHash, 12);

        /// <summary>
        /// Gets or sets the content Label.
        /// </summary>
        public string ContentLabel => $"块 {Summary.BlockCount.ToString(CultureInfo.InvariantCulture)} · 资产 {Summary.AssetCount.ToString(CultureInfo.InvariantCulture)}";

        /// <summary>
        /// Gets or sets the generation Id Label.
        /// </summary>
        public string GenerationIdLabel => ViewModelFormat.ShortHash(Summary.GenerationId, 16);
    }

    /// <summary>One block/asset blob fetched for a selected generation.</summary>
    public sealed class GenerationFileRowViewModel
    {
        /// <summary>
        /// Initializes a new instance of the GenerationFileRowViewModel class.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="kind">The kind.</param>
        /// <param name="content">The content.</param>
        /// <param name="sha256">The sha256.</param>
        /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
        public GenerationFileRowViewModel(string id, string kind, string content, string sha256)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            Id = id;
            KindLabel = kind;
            Content = content;
            Sha256Label = ViewModelFormat.ShortHash(sha256, 12);
        }

        /// <summary>
        /// Gets or sets the id.
        /// </summary>
        public string Id { get; }

        /// <summary>
        /// Gets or sets the kind Label.
        /// </summary>
        public string KindLabel { get; }

        /// <summary>
        /// Gets or sets the content.
        /// </summary>
        public string Content { get; }

        /// <summary>
        /// Gets or sets the sha256 Label.
        /// </summary>
        public string Sha256Label { get; }
    }
}
