using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using Dn42Daemon.Core.Bird;
using System;

namespace Dn42Daemon.Frontend.Controls
{
    /// <summary>
    /// Represents bird Completion Data.
    /// </summary>
    internal sealed class BirdCompletionData : ICompletionData
    {
        /// <summary>
        /// Backing field that stores the item.
        /// </summary>
        private readonly BirdCompletionItem _item;

        /// <summary>
        /// Initializes a new instance of the BirdCompletionData class.
        /// </summary>
        /// <param name="item">The item.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public BirdCompletionData(BirdCompletionItem item)
        {
            ArgumentNullException.ThrowIfNull(item);
            _item = item;
        }

        /// <summary>
        /// Gets or sets the image.
        /// </summary>
        public IImage Image => null!;

        /// <summary>
        /// Gets or sets the text.
        /// </summary>
        public string Text => _item.Label;

        /// <summary>
        /// Gets or sets the content.
        /// </summary>
        public object Content => _item.Label;

        /// <summary>
        /// Gets or sets the description.
        /// </summary>
        public object Description => string.IsNullOrWhiteSpace(_item.Detail) ? _item.Label : _item.Detail;

        /// <summary>
        /// Gets or sets the priority.
        /// </summary>
        public double Priority => _item.Kind == BirdCompletionKind.Snippet ? 1 : 0;

        /// <summary>
        /// Performs complete.
        /// </summary>
        /// <param name="textArea">The text Area.</param>
        /// <param name="completionSegment">The completion Segment.</param>
        /// <param name="insertionRequestEventArgs">The insertion Request Event Args.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs)
        {
            ArgumentNullException.ThrowIfNull(textArea);
            ArgumentNullException.ThrowIfNull(completionSegment);

            var insertion = _item.InsertText;
            var caretOffset = _item.CaretOffset;
            if (caretOffset >= 0 &&
                caretOffset + 2 <= insertion.Length &&
                insertion.AsSpan(caretOffset, 2).SequenceEqual("$0"))
            {
                insertion = insertion.Remove(caretOffset, 2);
            }
            else
            {
                caretOffset = -1;
            }

            textArea.Document.Replace(completionSegment, insertion);
            if (caretOffset >= 0)
            {
                textArea.Caret.Offset = completionSegment.Offset + caretOffset;
            }
        }
    }
}
