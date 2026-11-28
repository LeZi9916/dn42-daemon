using Avalonia.Controls;
using Dn42Daemon.Frontend.Services;

namespace Dn42Daemon.Frontend.Views;

/// <summary>
/// Window that displays main.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>The minimum logical width of the full desktop layout.</summary>
    internal const double CompactWidth = 1440;

    /// <summary>The logical width reserved for navigation in the desktop shell.</summary>
    internal const double NavigationWidth = 220;

    /// <summary>
    /// Initializes a new instance of the MainWindow class.
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
        UpdateDensity(Width);
        SizeChanged += (_, args) => UpdateDensity(args.NewSize.Width);
        Opened += (_, _) => WindowChrome.ApplyTheme(this);
        ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
    }

    /// <summary>Applies the compact workspace style below the desktop breakpoint.</summary>
    /// <param name="width">The window width in device-independent units.</param>
    private void UpdateDensity(double width)
    {
        Classes.Set("compact", width < CompactWidth);
    }
}
