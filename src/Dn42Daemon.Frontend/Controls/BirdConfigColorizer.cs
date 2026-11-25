using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Dn42Daemon.Core.Bird;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Dn42Daemon.Frontend.Controls
{
    /// <summary>
    /// Applies Bird-specific colors to an AvaloniaEdit document. Tokens are produced by
    /// the shared Core syntax analyzer so highlighting and diagnostics stay in sync.
    /// </summary>
    internal sealed class BirdConfigColorizer : DocumentColorizingTransformer
    {
        /// <summary>
        /// Backing field that stores the tokens By Line.
        /// </summary>
        private readonly Dictionary<int, List<BirdSyntaxToken>> _tokensByLine = [];
        /// <summary>
        /// Backing field that stores the error Lines.
        /// </summary>
        private readonly HashSet<int> _errorLines = [];
        /// <summary>
        /// Backing field that stores the brushes.
        /// </summary>
        private Dictionary<BirdSyntaxTokenKind, IBrush> _brushes = [];
        /// <summary>
        /// Backing field that stores the default Foreground.
        /// </summary>
        private IBrush _defaultForeground = Brushes.Gray;
        /// <summary>
        /// Backing field that stores the error Background.
        /// </summary>
        private IBrush _errorBackground = Brushes.Transparent;

        /// <summary>
        /// Updates the analysis.
        /// </summary>
        /// <param name="tokens">The tokens.</param>
        /// <param name="diagnostics">The diagnostics.</param>
        public void UpdateAnalysis(
            IReadOnlyList<BirdSyntaxToken> tokens,
            IReadOnlyList<BirdSyntaxDiagnostic> diagnostics)
        {
            _tokensByLine.Clear();
            foreach (var token in tokens)
            {
                if (token.IsTrivia && token.Kind != BirdSyntaxTokenKind.Comment)
                {
                    continue;
                }

                if (!_tokensByLine.TryGetValue(token.Line, out var lineTokens))
                {
                    lineTokens = [];
                    _tokensByLine[token.Line] = lineTokens;
                }

                lineTokens.Add(token);
            }

            _errorLines.Clear();
            foreach (var diagnostic in diagnostics)
            {
                if (diagnostic.Severity == BirdSyntaxSeverity.Error)
                {
                    _errorLines.Add(diagnostic.Line);
                }
            }
        }

        /// <summary>
        /// Refreshes the brushes.
        /// </summary>
        public void RefreshBrushes()
        {
            _brushes = new Dictionary<BirdSyntaxTokenKind, IBrush>
            {
                [BirdSyntaxTokenKind.Keyword] = Resolve("AppSyntaxKeyword", "#2F64E8"),
                [BirdSyntaxTokenKind.Type] = Resolve("AppSyntaxType", "#7C3AED"),
                [BirdSyntaxTokenKind.Builtin] = Resolve("AppSyntaxBuiltin", "#0E7490"),
                [BirdSyntaxTokenKind.Attribute] = Resolve("AppSyntaxAttribute", "#0F766E"),
                [BirdSyntaxTokenKind.Constant] = Resolve("AppSyntaxConstant", "#B45309"),
                [BirdSyntaxTokenKind.StringLiteral] = Resolve("AppSyntaxString", "#15803D"),
                [BirdSyntaxTokenKind.Comment] = Resolve("AppSyntaxComment", "#6B7A8F"),
                [BirdSyntaxTokenKind.Number] = Resolve("AppSyntaxNumber", "#C2410C"),
                [BirdSyntaxTokenKind.IpAddress] = Resolve("AppSyntaxNumber", "#C2410C"),
                [BirdSyntaxTokenKind.Prefix] = Resolve("AppSyntaxNumber", "#C2410C"),
                [BirdSyntaxTokenKind.Operator] = Resolve("AppSyntaxOperator", "#64748B"),
                [BirdSyntaxTokenKind.Punctuation] = Resolve("AppSyntaxOperator", "#64748B"),
                [BirdSyntaxTokenKind.Variable] = Resolve("AppSyntaxVariable", "#A21CAF", "#F0ABFC"),
                [BirdSyntaxTokenKind.Unknown] = Resolve("AppSyntaxError", "#C23B3B")
            };
            _defaultForeground = Resolve("AppTextPrimary", "#0F1B2D");
            _errorBackground = Resolve("AppSyntaxErrorBackground", "#26F87171");
        }

        /// <summary>
        /// Performs colorize Line.
        /// </summary>
        /// <param name="line">The line.</param>
        protected override void ColorizeLine(DocumentLine line)
        {
            if (line.Length == 0)
            {
                return;
            }

            if (_errorLines.Contains(line.LineNumber))
            {
                ChangeLinePart(line.Offset, line.EndOffset, element =>
                    element.TextRunProperties.SetBackgroundBrush(_errorBackground));
            }

            if (!_tokensByLine.TryGetValue(line.LineNumber, out var tokens))
            {
                return;
            }

            foreach (var token in tokens)
            {
                if (token.Length <= 0)
                {
                    continue;
                }

                var start = Math.Max(line.Offset, token.Start);
                var end = Math.Min(line.EndOffset, token.End);
                if (start >= end)
                {
                    continue;
                }

                var brush = _brushes.GetValueOrDefault(token.Kind, _defaultForeground);
                ChangeLinePart(start, end, element =>
                {
                    element.TextRunProperties.SetForegroundBrush(brush);
                    if (token.Kind == BirdSyntaxTokenKind.Comment)
                    {
                        var typeface = element.TextRunProperties.Typeface;
                        element.TextRunProperties.SetTypeface(new Typeface(
                            typeface.FontFamily,
                            FontStyle.Italic,
                            typeface.Weight,
                            typeface.Stretch));
                    }
                });
            }
        }

        /// <summary>
        /// Performs resolve.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="fallback">The fallback.</param>
        /// <param name="darkFallback">The optional dark Fallback.</param>
        /// <returns>The i Brush.</returns>
        private static IBrush Resolve(string key, string fallback, string? darkFallback = null)
        {
            if (Application.Current?.TryFindResource(key, out var value) == true && value is IBrush brush)
            {
                return brush;
            }

            var isDark = Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
            var color = isDark && darkFallback is not null ? darkFallback : fallback;
            return new SolidColorBrush(Color.Parse(color));
        }
    }
}
