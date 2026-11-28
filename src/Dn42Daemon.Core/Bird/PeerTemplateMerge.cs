namespace Dn42Daemon.Core.Bird;

/// <summary>Describes one conflicting region in a three-way peer source merge.</summary>
/// <param name="Index">The zero-based conflict index within the peer.</param>
/// <param name="BaseLine">The one-based base line at which the conflict begins.</param>
/// <param name="TemplateText">The updated template's lines.</param>
/// <param name="PeerText">The peer's edited lines.</param>
public sealed record PeerSourceConflict(int Index, int BaseLine, string? TemplateText, string? PeerText);

/// <summary>Contains the merged source or the unresolved regions.</summary>
/// <param name="Text">The complete source when every conflict is resolved.</param>
/// <param name="Conflicts">The regions still requiring a resolution.</param>
internal sealed record PeerSourceMergeResult(string? Text, IReadOnlyList<PeerSourceConflict> Conflicts);

/// <summary>Merges changes to symbolic BGP source without interpreting placeholders.</summary>
internal static class PeerTemplateMerge
{
    /// <summary>Merges the template and peer changes made from the same source.</summary>
    /// <param name="baseText">The original template source.</param>
    /// <param name="templateText">The updated template source.</param>
    /// <param name="peerText">The locally edited peer source.</param>
    /// <param name="resolutions">The text chosen for individual conflicts.</param>
    /// <returns>The merged text or a list of unresolved conflicts.</returns>
    internal static PeerSourceMergeResult Merge(
        string baseText, string templateText, string peerText, IReadOnlyDictionary<int, string?>? resolutions)
    {
        baseText = baseText.ReplaceLineEndings("\n");
        templateText = templateText.ReplaceLineEndings("\n");
        peerText = peerText.ReplaceLineEndings("\n");
        if (baseText == templateText || peerText == templateText)
        {
            return new(peerText, []);
        }

        if (baseText == peerText)
        {
            return new(templateText, []);
        }

        var original = baseText.Split('\n');
        var templateChanges = Diff(original, templateText.Split('\n'), true).ToArray();
        var peerChanges = Diff(original, peerText.Split('\n'), false).ToArray();
        var changes = templateChanges.Where(change => !IsRepeatedInsertion(change, peerChanges))
            .Concat(peerChanges.Where(change => !IsRepeatedInsertion(change, templateChanges)))
            .OrderBy(static change => change.Start)
            .ThenBy(static change => change.End)
            .ToArray();

        var result = new List<string>();
        var conflicts = new List<PeerSourceConflict>();
        var position = 0;
        var conflictIndex = 0;
        for (var first = 0; first < changes.Length;)
        {
            var start = changes[first].Start;
            var end = changes[first].End;
            var next = first + 1;
            while (next < changes.Length && (changes[next].Start < end ||
                   (changes[next].Start == start && changes[next].End == end)))
            {
                end = Math.Max(end, changes[next].End);
                next++;
            }

            result.AddRange(original[position..start]);
            var region = changes[first..next];
            var template = region.Where(static change => change.IsTemplate).ToArray();
            var peer = region.Where(static change => !change.IsTemplate).ToArray();
            var templateLines = Apply(original, start, end, template);
            var peerLines = Apply(original, start, end, peer);
            if (template.Length == 0)
            {
                result.AddRange(peerLines);
            }
            else if (peer.Length == 0 || templateLines.SequenceEqual(peerLines, StringComparer.Ordinal))
            {
                result.AddRange(templateLines);
            }
            else
            {
                if (resolutions?.TryGetValue(conflictIndex, out var resolution) == true)
                {
                    if (resolution is not null)
                    {
                        result.AddRange(resolution.ReplaceLineEndings("\n").Split('\n'));
                    }
                }
                else
                {
                    conflicts.Add(new PeerSourceConflict(conflictIndex, start + 1,
                        templateLines.Count == 0 ? null : string.Join('\n', templateLines),
                        peerLines.Count == 0 ? null : string.Join('\n', peerLines)));
                }

                conflictIndex++;
            }

            position = end;
            first = next;
        }

        result.AddRange(original[position..]);
        return new(conflicts.Count == 0 ? string.Join('\n', result) : null, conflicts);
    }

    /// <summary>Applies one side's line changes within a region of the base text.</summary>
    /// <param name="original">The base lines.</param>
    /// <param name="start">The region start.</param>
    /// <param name="end">The exclusive region end.</param>
    /// <param name="changes">One side's changes in source order.</param>
    /// <returns>The changed lines for the region.</returns>
    private static List<string> Apply(string[] original, int start, int end, Change[] changes)
    {
        var lines = new List<string>();
        var position = start;
        foreach (var change in changes)
        {
            lines.AddRange(original[position..change.Start]);
            lines.AddRange(change.Replacement);
            position = change.End;
        }

        lines.AddRange(original[position..end]);
        return lines;
    }

    /// <summary>Finds replacement ranges between matching lines.</summary>
    /// <param name="original">The base lines.</param>
    /// <param name="updated">The edited lines.</param>
    /// <param name="isTemplate">Whether these edits belong to the template.</param>
    /// <returns>The ordered changes for one side.</returns>
    private static IEnumerable<Change> Diff(string[] original, string[] updated, bool isTemplate)
    {
        var matches = new List<(int Original, int Updated)>();
        FindMatches(original, 0, original.Length, updated, 0, updated.Length, matches);
        matches.Add((original.Length, updated.Length));
        var originalStart = 0;
        var updatedStart = 0;
        foreach (var (originalMatch, updatedMatch) in matches)
        {
            var removed = originalMatch - originalStart;
            var added = updatedMatch - updatedStart;
            if (removed > 1 && (removed == added || added == 0))
            {
                // Preserve individual line boundaries when the edit has an obvious alignment.
                for (var offset = 0; offset < removed; offset++)
                {
                    var start = originalStart + offset;
                    yield return new Change(start, start + 1, added == 0 ? [] : [updated[updatedStart + offset]], isTemplate);
                }
            }
            else if (removed > 0 || added > 0)
            {
                yield return new Change(originalStart, originalMatch, updated[updatedStart..updatedMatch], isTemplate);
            }

            originalStart = originalMatch + 1;
            updatedStart = updatedMatch + 1;
        }
    }

    /// <summary>Checks for an insertion already included at the edge of the other side's replacement.</summary>
    /// <param name="change">The candidate change.</param>
    /// <param name="otherSide">The edits from the other side.</param>
    /// <returns>Whether both sides inserted the same lines at the same boundary.</returns>
    private static bool IsRepeatedInsertion(Change change, Change[] otherSide)
    {
        if (change.Start != change.End)
        {
            return false;
        }

        foreach (var other in otherSide)
        {
            var length = change.Replacement.Length;
            if (other.Start == other.End || other.Replacement.Length <= length)
            {
                continue;
            }

            if ((other.Start == change.Start &&
                 other.Replacement.AsSpan(0, length).SequenceEqual(change.Replacement)) ||
                (other.End == change.Start &&
                 other.Replacement.AsSpan(other.Replacement.Length - length).SequenceEqual(change.Replacement)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Finds a longest common subsequence with linear-space row calculations.</summary>
    /// <param name="original">The base lines.</param>
    /// <param name="start">The base range start.</param>
    /// <param name="end">The exclusive base range end.</param>
    /// <param name="updated">The edited lines.</param>
    /// <param name="otherStart">The edited range start.</param>
    /// <param name="otherEnd">The exclusive edited range end.</param>
    /// <param name="matches">The ordered destination for matching line positions.</param>
    private static void FindMatches(
        string[] original, int start, int end, string[] updated, int otherStart, int otherEnd,
        List<(int Original, int Updated)> matches)
    {
        while (start < end && otherStart < otherEnd && original[start] == updated[otherStart])
        {
            matches.Add((start++, otherStart++));
        }

        var suffix = 0;
        while (start < end && otherStart < otherEnd && original[end - 1] == updated[otherEnd - 1])
        {
            end--;
            otherEnd--;
            suffix++;
        }

        if (end - start == 1 && otherStart < otherEnd)
        {
            var match = Array.IndexOf(updated, original[start], otherStart, otherEnd - otherStart);
            if (match >= 0)
            {
                matches.Add((start, match));
            }
        }
        else if (start < end && otherStart < otherEnd)
        {
            var middle = start + ((end - start) / 2);
            var split = FindSplit(original, start, middle, end, updated, otherStart, otherEnd);
            FindMatches(original, start, middle, updated, otherStart, split, matches);
            FindMatches(original, middle, end, updated, split, otherEnd, matches);
        }

        for (var index = 0; index < suffix; index++)
        {
            matches.Add((end + index, otherEnd + index));
        }
    }

    /// <summary>Finds the corresponding split in the edited range.</summary>
    /// <param name="original">The base lines.</param>
    /// <param name="start">The base range start.</param>
    /// <param name="middle">The base split.</param>
    /// <param name="end">The exclusive base range end.</param>
    /// <param name="updated">The edited lines.</param>
    /// <param name="otherStart">The edited range start.</param>
    /// <param name="otherEnd">The exclusive edited range end.</param>
    /// <returns>The edited range split.</returns>
    private static int FindSplit(
        string[] original, int start, int middle, int end, string[] updated, int otherStart, int otherEnd)
    {
        var width = otherEnd - otherStart;
        var forward = Lengths(original.AsSpan(start, middle - start), updated.AsSpan(otherStart, width), false);
        var backward = Lengths(original.AsSpan(middle, end - middle), updated.AsSpan(otherStart, width), true);
        var best = -1;
        var split = 0;
        for (var offset = 0; offset <= width; offset++)
        {
            var length = forward[offset] + backward[width - offset];
            if (length > best)
            {
                best = length;
                split = offset;
            }
        }

        return otherStart + split;
    }

    /// <summary>Calculates subsequence lengths for each prefix in the selected direction.</summary>
    /// <param name="original">The base range.</param>
    /// <param name="updated">The edited range.</param>
    /// <param name="reverse">Whether to compare from the end of both ranges.</param>
    /// <returns>The lengths for each prefix.</returns>
    private static int[] Lengths(ReadOnlySpan<string> original, ReadOnlySpan<string> updated, bool reverse)
    {
        var lengths = new int[updated.Length + 1];
        for (var row = 0; row < original.Length; row++)
        {
            var line = reverse ? original[^(row + 1)] : original[row];
            var diagonal = 0;
            for (var column = 1; column <= updated.Length; column++)
            {
                var previous = lengths[column];
                var other = reverse ? updated[^column] : updated[column - 1];
                lengths[column] = line == other ? diagonal + 1 : Math.Max(previous, lengths[column - 1]);
                diagonal = previous;
            }
        }

        return lengths;
    }

    /// <summary>Represents one line replacement in the base source.</summary>
    /// <param name="Start">The first replaced line.</param>
    /// <param name="End">The exclusive end of the replaced range.</param>
    /// <param name="Replacement">The replacement lines.</param>
    /// <param name="IsTemplate">Whether these changes belong to the template.</param>
    private sealed record Change(int Start, int End, string[] Replacement, bool IsTemplate);
}
