using System.Text;

namespace Dn42Daemon.Core.Bird;

/// <summary>A half-open source range for an editable BIRD setting.</summary>
/// <param name="Start">The first character of the setting.</param>
/// <param name="End">The first character after the setting.</param>
internal readonly record struct BirdPeerSourceRange(int Start, int End);

/// <summary>Preserves the source and order of every statement outside an edited setting.</summary>
internal sealed class BirdPeerSource
{
    /// <summary>The original source text for the entire Peer or channel.</summary>
    private readonly string _text;

    /// <summary>The character before which new settings are inserted.</summary>
    private readonly int _bodyEnd;

    /// <summary>The indentation to use when adding settings to the body.</summary>
    private readonly string _indent;

    /// <summary>The original ranges associated with each editable setting.</summary>
    private readonly Dictionary<string, List<BirdPeerSourceRange>> _ranges = new(StringComparer.Ordinal);

    /// <summary>Creates a source representation for a block.</summary>
    /// <param name="text">The original source text.</param>
    /// <param name="bodyEnd">The offset of the closing brace.</param>
    /// <param name="indent">The indentation for settings added to the block.</param>
    internal BirdPeerSource(string text, int bodyEnd, string indent)
    {
        _text = text;
        _bodyEnd = bodyEnd;
        _indent = indent;
    }

    /// <summary>Gets or sets the original values to compare against new form values.</summary>
    internal Dictionary<string, string> OriginalFields { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Records a source range controlled by a structured field.</summary>
    /// <param name="field">The field corresponding to the source location.</param>
    /// <param name="start">The first character of the setting.</param>
    /// <param name="end">The end of the setting.</param>
    internal void Add(string field, int start, int end)
    {
        if (!_ranges.TryGetValue(field, out var items))
        {
            items = [];
            _ranges.Add(field, items);
        }

        items.Add(new BirdPeerSourceRange(start, end));
    }

    /// <summary>Writes an edit against the retained source.</summary>
    /// <param name="values">The new structured fields and their canonical syntax.</param>
    /// <param name="render">Renders a changed field at its original location.</param>
    /// <returns>The source with only the intended field changes applied.</returns>
    /// <exception cref="ArgumentException">A rewrite cannot preserve the positions of interleaved settings.</exception>
    internal string Rewrite(Dictionary<string, string> values, Func<string, string> render)
    {
        var edited = new List<(BirdPeerSourceRange Range, string Text)>();
        var inserted = new StringBuilder();
        var newline = _text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        foreach (var (field, value) in values)
        {
            if (OriginalFields.GetValueOrDefault(field) == value)
            {
                continue;
            }

            var replacement = render(field);
            if (!_ranges.TryGetValue(field, out var ranges))
            {
                if (replacement.Length > 0)
                {
                    inserted.Append(newline).Append(_indent).Append(replacement);
                }

                continue;
            }

            if (field == BirdPeerConfigWriter.ExtraField)
            {
                var lines = BirdPeerConfigParser.GetStatements(replacement);
                if (lines.Count == ranges.Count)
                {
                    for (var index = 0; index < ranges.Count; index++)
                    {
                        edited.Add((ranges[index], lines[index]));
                    }

                    continue;
                }

                for (var index = 1; index < ranges.Count; index++)
                {
                    if (!string.IsNullOrWhiteSpace(_text[ranges[index - 1].End..ranges[index].Start]))
                    {
                        throw new ArgumentException("额外配置分散在其他语句或注释之间。请在 Bird 配置块中调整语句数量。");
                    }
                }

                edited.Add((new BirdPeerSourceRange(ranges[0].Start, ranges[^1].End), replacement));
                continue;
            }

            if (field == nameof(BirdPeerDefinition.LocalAs) && ranges.Count > 1)
            {
                for (var index = 1; index < ranges.Count; index++)
                {
                    if (!string.IsNullOrWhiteSpace(_text[ranges[index - 1].End..ranges[index].Start]))
                    {
                        throw new ArgumentException("local 子句之间有其他配置。请在 Bird 配置块中修改，避免改变源地址设置的顺序。");
                    }
                }
            }

            for (var index = 0; index < ranges.Count; index++)
            {
                var range = ranges[index];
                var text = index == ranges.Count - 1 ? replacement : string.Empty;
                if (range.Start == range.End && text.Length > 0)
                {
                    text = " " + text + " ";
                }

                edited.Add((range, text));
            }
        }

        if (inserted.Length > 0)
        {
            inserted.Append(newline).Append(_indent.AsSpan(0, _indent.Length - 4));
            edited.Add((new BirdPeerSourceRange(_bodyEnd, _bodyEnd), inserted.ToString()));
        }

        var result = new StringBuilder(_text.Length);
        var position = 0;
        foreach (var (range, replacement) in edited.OrderBy(static edit => edit.Range.Start).ThenBy(static edit => edit.Range.End))
        {
            result.Append(_text.AsSpan(position, range.Start - position));
            result.Append(replacement);
            position = range.End;
        }

        return result.Append(_text.AsSpan(position)).ToString();
    }

    /// <summary>Writes a channel inside its original statement, rebasing the body field offsets.</summary>
    /// <param name="start">The first character of the channel declaration.</param>
    /// <param name="end">The end of the channel declaration.</param>
    /// <returns>A source object for the channel alone.</returns>
    internal BirdPeerSource Slice(int start, int end)
    {
        var source = new BirdPeerSource(_text[start..end], _bodyEnd - start, _indent);
        foreach (var (field, ranges) in _ranges)
        {
            foreach (var range in ranges)
            {
                source.Add(field, range.Start - start, range.End - start);
            }
        }

        return source;
    }
}
