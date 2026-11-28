using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using AvaloniaEdit;
using Dn42Daemon.Frontend.Controls;
using Dn42Daemon.Frontend.Services;
using System.Reflection;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Verifies the bird editor colorizer resolves theme-aware syntax brushes in both themes.
/// </summary>
public sealed class BirdSyntaxColorTests
{
    /// <summary>Checks the displayed AvaloniaEdit document uses multiple rendered foreground colors.</summary>
    /// <param name="preview">The preview attached to a laid-out window.</param>
    internal static void AssertHighlighted(BirdConfigPreviewText preview)
    {
        var editor = Assert.Single(preview.GetVisualDescendants().OfType<TextEditor>());
        Assert.True(editor.IsReadOnly);
        editor.TextArea.TextView.EnsureVisualLines();
        var colors = editor.TextArea.TextView.VisualLines.SelectMany(line => line.Elements)
            .Select(element => element.TextRunProperties.ForegroundBrush)
            .OfType<ISolidColorBrush>()
            .Select(brush => brush.Color)
            .Distinct()
            .ToList();
        Assert.True(colors.Count > 1, "Expected syntax colors in the rendered document.");
    }

    /// <summary>Checks color ranges after replacing the preview document with a multiline comment.</summary>
    [AvaloniaFact]
    public void PreviewColorsUpdatedMultilineSource()
    {
        var preview = new BirdConfigPreviewText { Text = "protocol bgp test { }" };
        var window = new Window { Width = 480, Height = 240, Content = preview };
        window.Show();
        try
        {
            AssertHighlighted(preview);
            preview.Text = "/* first line\r\nsecond line */\r\nprotocol bgp replacement { }";
            window.UpdateLayout();

            var editor = Assert.Single(preview.GetVisualDescendants().OfType<TextEditor>());
            var view = editor.TextArea.TextView;
            view.EnsureVisualLines();
            Assert.Equal(preview.Text, editor.Text);
            var comment = view.VisualLines[0].Elements[0].TextRunProperties.ForegroundBrush;
            Assert.Equal(comment, view.VisualLines[1].Elements[0].TextRunProperties.ForegroundBrush);
            Assert.NotEqual(comment, view.VisualLines[2].Elements[0].TextRunProperties.ForegroundBrush);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Reads the colorizer's resolved foreground brush for a token kind.
    /// </summary>
    /// <param name="editor">The editor.</param>
    /// <param name="kind">The token kind.</param>
    /// <returns>The resolved brush color.</returns>
    private static Color GetBrushColor(BirdConfigEditor editor, Core.Bird.BirdSyntaxTokenKind kind)
    {
        var colorizerField = typeof(BirdConfigEditor).GetField("_colorizer", BindingFlags.NonPublic | BindingFlags.Instance);
        var colorizer = colorizerField?.GetValue(editor);
        var brushesField = colorizer?.GetType().GetField("_brushes", BindingFlags.NonPublic | BindingFlags.Instance);
        if (brushesField?.GetValue(colorizer) is not System.Collections.IDictionary brushes)
        {
            throw new InvalidOperationException("Colorizer brushes not available.");
        }

        return brushes[kind] is SolidColorBrush brush ? brush.Color : throw new InvalidOperationException("Brush not found.");
    }

    /// <summary>
    /// Ensures dark mode resolves the light-on-dark syntax palette from Theme.axaml.
    /// </summary>
    [AvaloniaFact]
    public void DarkModeUsesLightSyntaxColors()
    {
        ThemeManager.Apply(AppSettings.ThemeDark);
        try
        {
            var editor = new BirdConfigEditor();

            Assert.Equal(Color.Parse("#8FB4FF"), GetBrushColor(editor, Core.Bird.BirdSyntaxTokenKind.Keyword));
            Assert.Equal(Color.Parse("#C4A7FF"), GetBrushColor(editor, Core.Bird.BirdSyntaxTokenKind.Type));
            Assert.Equal(Color.Parse("#86EFAC"), GetBrushColor(editor, Core.Bird.BirdSyntaxTokenKind.StringLiteral));
            Assert.Equal(Color.Parse("#F0ABFC"), GetBrushColor(editor, Core.Bird.BirdSyntaxTokenKind.Variable));
        }
        finally
        {
            ThemeManager.Apply(AppSettings.ThemeSystem);
        }
    }

    /// <summary>
    /// Ensures light mode resolves the dark-on-light syntax palette from Theme.axaml.
    /// </summary>
    [AvaloniaFact]
    public void LightModeUsesDarkSyntaxColors()
    {
        ThemeManager.Apply(AppSettings.ThemeLight);
        try
        {
            var editor = new BirdConfigEditor();

            Assert.Equal(Color.Parse("#2F64E8"), GetBrushColor(editor, Core.Bird.BirdSyntaxTokenKind.Keyword));
            Assert.Equal(Color.Parse("#7C3AED"), GetBrushColor(editor, Core.Bird.BirdSyntaxTokenKind.Type));
            Assert.Equal(Color.Parse("#15803D"), GetBrushColor(editor, Core.Bird.BirdSyntaxTokenKind.StringLiteral));
            Assert.Equal(Color.Parse("#A21CAF"), GetBrushColor(editor, Core.Bird.BirdSyntaxTokenKind.Variable));
        }
        finally
        {
            ThemeManager.Apply(AppSettings.ThemeSystem);
        }
    }
}
