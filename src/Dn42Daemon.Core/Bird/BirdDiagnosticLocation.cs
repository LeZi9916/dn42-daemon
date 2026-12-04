using System.Globalization;
using System.Text.RegularExpressions;

namespace Dn42Daemon.Core.Bird;

/// <summary>Reads source coordinates from BIRD parser diagnostics.</summary>
public static partial class BirdDiagnosticLocation
{
    /// <summary>Reads the leading source path and one-based position in a diagnostic.</summary>
    /// <param name="diagnostic">The original line emitted by BIRD.</param>
    /// <returns>The path, line, and optional UTF-8 byte column, or null if the line has no location.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="diagnostic"/> is null.</exception>
    public static (string Path, int Line, int? ByteColumn)? Parse(string diagnostic)
    {
        var match = LocationPattern().Match(diagnostic);
        if (!match.Success ||
            !int.TryParse(match.Groups["line"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var line) ||
            line < 1)
        {
            return null;
        }

        var column = int.TryParse(match.Groups["column"].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var value) &&
                     value > 0 ? (int?)value : null;
        return (match.Groups["path"].Value, line, column);
    }

    /// <summary>Matches BIRD path and line prefixes with an optional signed column and a diagnostic suffix.</summary>
    /// <returns>The generated diagnostic location pattern.</returns>
    [GeneratedRegex(@"^(?:bird: )?(?<path>.+?):(?<line>[0-9]+)(?::(?<column>-?[0-9]+))?:?(?=[ \t]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex LocationPattern();
}
