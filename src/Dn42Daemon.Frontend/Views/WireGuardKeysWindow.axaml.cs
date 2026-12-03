using Avalonia.Controls;
using Avalonia.Interactivity;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views;

/// <summary>Displays the project's WireGuard key management dialog.</summary>
public partial class WireGuardKeysWindow : Window
{
    /// <summary>Creates the dialog and applies the host window theme.</summary>
    public WireGuardKeysWindow()
    {
        InitializeComponent();
        Opened += (_, _) => WindowChrome.ApplyTheme(this);
        ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
    }

    /// <summary>Clears transient import input when the dialog closes.</summary>
    /// <param name="e">Event arguments for the closed window.</param>
    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is WireGuardKeysViewModel viewModel)
        {
            viewModel.ImportValue = string.Empty;
        }

        base.OnClosed(e);
    }

    /// <summary>Closes the key manager.</summary>
    /// <param name="sender">The close button.</param>
    /// <param name="e">The routed click event.</param>
    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        Close();
    }
}
