using Avalonia;
using Avalonia.Controls;
using Dn42Daemon.Core.Bird;

namespace Dn42Daemon.Frontend.Controls;

/// <summary>Displays a selectable, read-only BIRD configuration with syntax highlighting.</summary>
public partial class BirdConfigPreviewText : UserControl
{
    /// <summary>Identifies the displayed BIRD source property.</summary>
    public static readonly StyledProperty<string?> TextProperty =
        AvaloniaProperty.Register<BirdConfigPreviewText, string?>(nameof(Text));

    /// <summary>Applies the BIRD token colors to the preview document.</summary>
    private readonly BirdConfigColorizer _colorizer = new();

    /// <summary>Initializes the read-only editor and its syntax colors.</summary>
    public BirdConfigPreviewText()
    {
        InitializeComponent();
        Editor.TextArea.TextView.LineTransformers.Add(_colorizer);
        ActualThemeVariantChanged += (_, _) => RefreshBrushes();
        RefreshBrushes();
    }

    /// <summary>Gets or sets the source to display.</summary>
    public string? Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>Retokenizes the preview when the displayed source changes.</summary>
    /// <param name="change">The observed Avalonia property change.</param>
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (Editor is null)
        {
            return;
        }

        if (change.Property == TextProperty)
        {
            var text = Text ?? string.Empty;
            _colorizer.UpdateAnalysis(BirdConfigLexer.Tokenize(text), []);
            Editor.Text = text;
            Editor.TextArea.TextView.Redraw();
        }
    }

    /// <summary>Refreshes the syntax palette and redraws visible lines.</summary>
    private void RefreshBrushes()
    {
        _colorizer.RefreshBrushes();
        Editor.TextArea.TextView.Redraw();
    }
}
