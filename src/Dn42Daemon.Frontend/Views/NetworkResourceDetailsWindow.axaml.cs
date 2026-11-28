using Avalonia.Controls;
using Avalonia.Interactivity;
using Dn42Daemon.Frontend.Services;

namespace Dn42Daemon.Frontend.Views;

/// <summary>Displays the reported configuration and telemetry for a live network resource.</summary>
public partial class NetworkResourceDetailsWindow : Window
{
    /// <summary>Creates the read-only details window.</summary>
    public NetworkResourceDetailsWindow()
    {
        InitializeComponent();
        Opened += (_, _) => WindowChrome.ApplyTheme(this);
        ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
    }

    /// <summary>Closes the read-only resource details dialog.</summary>
    /// <param name="sender">The close button.</param>
    /// <param name="e">The routed click event.</param>
    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
