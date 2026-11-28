using Avalonia.Controls;
using Avalonia.Threading;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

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

    /// <summary>Schedules refreshes on the UI dispatcher for the lifetime of the window.</summary>
    private readonly DispatcherTimer _nodeRefreshTimer = new()
    {
        Interval = TimeSpan.FromSeconds(15)
    };

    /// <summary>
    /// Initializes a new instance of the MainWindow class.
    /// </summary>
    public MainWindow()
    {
        InitializeComponent();
        UpdateDensity(Width);
        SizeChanged += (_, args) => UpdateDensity(args.NewSize.Width);
        _nodeRefreshTimer.Tick += OnNodeRefreshTick;
        Opened += (_, _) =>
        {
            WindowChrome.ApplyTheme(this);
            _nodeRefreshTimer.Start();
        };
        Closed += (_, _) => _nodeRefreshTimer.Stop();
        ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
    }

    /// <summary>Refreshes the selected node and checks for newer confirmed configuration.</summary>
    /// <param name="sender">The dispatcher timer.</param>
    /// <param name="e">The tick event arguments.</param>
    private async void OnNodeRefreshTick(object? sender, EventArgs e)
    {
        if (DataContext is MainWindowViewModel model)
        {
            await model.RefreshSelectedNodeAsync(() => OwnedWindows.Count == 0);
        }
    }

    /// <summary>Applies the compact workspace style below the desktop breakpoint.</summary>
    /// <param name="width">The window width in device-independent units.</param>
    private void UpdateDensity(double width)
    {
        Classes.Set("compact", width < CompactWidth);
    }
}
