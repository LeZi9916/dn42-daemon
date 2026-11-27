using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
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
