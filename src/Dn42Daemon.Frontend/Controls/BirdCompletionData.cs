using Avalonia.Media;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using Dn42Daemon.Core.Bird;
using System;

namespace Dn42Daemon.Frontend.Controls
{
    internal sealed class BirdCompletionData : ICompletionData
    {
        private readonly BirdCompletionItem _item;

        public BirdCompletionData(BirdCompletionItem item)
        {
            ArgumentNullException.ThrowIfNull(item);
            _item = item;
        }

        public IImage Image => null!;

        public string Text => _item.Label;

        public object Content => _item.Label;

        public object Description => string.IsNullOrWhiteSpace(_item.Detail) ? _item.Label : _item.Detail;

        public double Priority => _item.Kind == BirdCompletionKind.Snippet ? 1 : 0;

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
