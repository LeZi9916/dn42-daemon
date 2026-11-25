using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Frontend.Services;
using System;
using System.Collections.Generic;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Presentation state for <c>BirdConfigPreview</c>. The view model owns no project state:
    /// it renders whatever the injected <see cref="Func{BirdPreviewResult}"/> returns, which keeps
    /// it unit-testable and lets callers decide whether the preview comes from the saved project,
    /// an unsaved node form or a set of draft blocks.
    /// </summary>
    /// <example>
    /// <code>
    /// var preview = new BirdPreviewViewModel(() => BirdPreviewBuilder.Build(new BirdPreviewRequest
    /// {
    ///     Snapshot = snapshot,
    ///     NodeName = nodeName,
    ///     Node = draftNodeConfiguration,
    ///     DraftBlocks = draftBlocks,
    ///     BirdRoot = birdRoot
    /// }));
    /// preview.Refresh();
    /// </code>
    /// </example>
    public sealed partial class BirdPreviewViewModel : ObservableObject
    {
        /// <summary>
        /// Defines the empty Hash constant.
        /// </summary>
        private const string EmptyHash = "—";

        /// <summary>
        /// Backing field that stores the builder.
        /// </summary>
        private readonly Func<BirdPreviewResult> _builder;
        /// <summary>
        /// Backing field that stores the warnings.
        /// </summary>
        private IReadOnlyList<string> _warnings = [];

        /// <summary>
        /// Initializes a new instance of the BirdPreviewViewModel class.
        /// </summary>
        /// <param name="builder">The builder.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public BirdPreviewViewModel(Func<BirdPreviewResult> builder)
        {
            ArgumentNullException.ThrowIfNull(builder);
            _builder = builder;
        }

        /// <summary>Convenience constructor for the common "build from a fixed request" case.</summary>
        public BirdPreviewViewModel(BirdPreviewRequest request)
        {
            ArgumentNullException.ThrowIfNull(request);
            _builder = () => BirdPreviewBuilder.Build(request);
        }

        /// <summary>Final bird.conf text; empty until a successful refresh.</summary>
        [ObservableProperty]
        private string _previewText = string.Empty;

        /// <summary>SHA-256 of the generated bird.conf (displayed as an em dash before the first refresh).</summary>
        [ObservableProperty]
        private string _previewHash = EmptyHash;

        /// <summary>Hash over the effective block set plus the bird.conf hash.</summary>
        [ObservableProperty]
        private string _effectiveHash = EmptyHash;

        /// <summary>
        /// Backing field for the status Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _statusText = "尚未生成预览。";

        /// <summary>
        /// Backing field for the has Error observable property.
        /// </summary>
        [ObservableProperty]
        private bool _hasError;

        /// <summary>
        /// Backing field for the error Text observable property.
        /// </summary>
        [ObservableProperty]
        private string _errorText = string.Empty;

        /// <summary>Set when the underlying project/node changed after the last refresh.</summary>
        [ObservableProperty]
        private bool _isStale;

        /// <summary>True when the preview was built from draft blocks.</summary>
        [ObservableProperty]
        private bool _isDirty;

        /// <summary>Blocks in the merged output.</summary>
        [ObservableProperty]
        private int _blockCount;

        /// <summary>Files the daemon would write for this node.</summary>
        [ObservableProperty]
        private int _fileCount;

        /// <summary>
        /// Backing field for the draft Count observable property.
        /// </summary>
        [ObservableProperty]
        private int _draftCount;

        /// <summary>
        /// Gets or sets the warnings.
        /// </summary>
        public IReadOnlyList<string> Warnings => _warnings;

        /// <summary>
        /// Gets a value indicating whether warnings is available.
        /// </summary>
        public bool HasWarnings => _warnings.Count > 0;

        /// <summary>
        /// Gets or sets the warnings Text.
        /// </summary>
        public string WarningsText => string.Join(Environment.NewLine, _warnings);

        /// <summary>
        /// Gets a value indicating whether preview is available.
        /// </summary>
        public bool HasPreview => !string.IsNullOrEmpty(PreviewText);

        /// <summary>
        /// Gets a value indicating whether empty is active.
        /// </summary>
        public bool IsEmpty => string.IsNullOrEmpty(PreviewText);

        /// <summary>Peers parsed from the rendered (managed) node blocks of the last preview.</summary>
        public IReadOnlyList<BirdPeerDefinition> Peers { get; private set; } = [];

        /// <summary>Last result handed out by the builder, or <c>null</c> after a failure or <see cref="Clear"/>.</summary>
        public BirdPreviewResult? LastResult { get; private set; }

        /// <summary>
        /// Runs the injected builder and copies its result into the observable state. Failures are
        /// shown as an error state instead of being thrown.
        /// </summary>
        public void Refresh()
        {
            BirdPreviewResult result;
            try
            {
                result = _builder();
            }
            catch (Exception ex)
            {
                ApplyFailure("预览生成时发生异常：" + ex.Message);
                return;
            }

            if (result is null)
            {
                ApplyFailure("预览生成器没有返回结果。");
                return;
            }

            if (!result.Success)
            {
                ApplyFailure(string.IsNullOrWhiteSpace(result.ErrorMessage) ? "预览生成失败。" : result.ErrorMessage);
                return;
            }

            LastResult = result;
            PreviewText = result.BirdConf;
            PreviewHash = FormatHash(result.BirdConfHash);
            EffectiveHash = FormatHash(result.EffectiveHash);
            BlockCount = result.BlockCount;
            FileCount = result.FileCount;
            DraftCount = result.DraftCount;
            Peers = result.Peers;
            NotifyPreviewCollectionsChanged();
            SetWarnings(result.Warnings);
            HasError = false;
            ErrorText = string.Empty;
            IsStale = false;
            IsDirty = result.DraftCount > 0;
            StatusText = string.IsNullOrWhiteSpace(result.Summary) ? "预览已生成。" : result.Summary;
        }

        /// <summary>Marks the shown preview as outdated (for example after an edit) without discarding it.</summary>
        public void MarkStale(string reason)
        {
            if (!string.IsNullOrWhiteSpace(reason))
            {
                StatusText = reason;
            }

            IsStale = true;
        }

        /// <summary>Resets the card to an empty state with a caller supplied explanation.</summary>
        public void Clear(string message)
        {
            LastResult = null;
            PreviewText = string.Empty;
            PreviewHash = EmptyHash;
            EffectiveHash = EmptyHash;
            BlockCount = 0;
            FileCount = 0;
            DraftCount = 0;
            Peers = [];
            NotifyPreviewCollectionsChanged();
            SetWarnings([]);
            HasError = false;
            ErrorText = string.Empty;
            IsStale = false;
            IsDirty = false;
            StatusText = string.IsNullOrWhiteSpace(message) ? "尚未生成预览。" : message;
        }

        /// <summary>
        /// Refreshes the preview.
        /// </summary>
        [RelayCommand]
        private void RefreshPreview()
        {
            Refresh();
        }

        /// <summary>
        /// Handles the preview Text Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnPreviewTextChanged(string value)
        {
            OnPropertyChanged(nameof(HasPreview));
            OnPropertyChanged(nameof(IsEmpty));
        }

        /// <summary>
        /// Applies the failure.
        /// </summary>
        /// <param name="message">The message.</param>
        private void ApplyFailure(string message)
        {
            LastResult = null;
            PreviewText = string.Empty;
            PreviewHash = EmptyHash;
            EffectiveHash = EmptyHash;
            BlockCount = 0;
            FileCount = 0;
            DraftCount = 0;
            Peers = [];
            SetWarnings([]);
            HasError = true;
            ErrorText = message;
            IsStale = false;
            IsDirty = false;
            NotifyPreviewCollectionsChanged();
            StatusText = "预览生成失败";
        }

        /// <summary>
        /// Raises the preview Collections Changed notification.
        /// </summary>
        private void NotifyPreviewCollectionsChanged()
        {
            OnPropertyChanged(nameof(Peers));
            OnPropertyChanged(nameof(LastResult));
        }

        /// <summary>
        /// Sets the warnings.
        /// </summary>
        /// <param name="warnings">The warnings.</param>
        private void SetWarnings(IReadOnlyList<string> warnings)
        {
            _warnings = warnings ?? [];
            OnPropertyChanged(nameof(Warnings));
            OnPropertyChanged(nameof(HasWarnings));
            OnPropertyChanged(nameof(WarningsText));
        }

        /// <summary>
        /// Performs format Hash.
        /// </summary>
        /// <param name="hash">The hash.</param>
        /// <returns>The string.</returns>
        private static string FormatHash(string hash)
        {
            return string.IsNullOrWhiteSpace(hash) ? EmptyHash : hash;
        }
    }
}
