using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Layout-level checks for the network page.
/// </summary>
public sealed class NetworkViewLayoutTests
{
    /// <summary>
    /// Ensures the live-state card uses bounded Auto rows instead of a stray star row.
    /// </summary>
    [AvaloniaFact]
    public void LiveStateCardUsesAutoRows()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();
        var window = new MainWindow { DataContext = main, Width = 1440, Height = 900 };

        window.Show();
        try
        {
            main.ShowNetworkCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var networkView = window.GetVisualDescendants().OfType<NetworkView>().Single();
            var grid = networkView.FindControl<Grid>("LiveStateGrid");
            Assert.NotNull(grid);
            Assert.Equal(4, grid!.RowDefinitions.Count);
            Assert.Equal(GridLength.Auto, grid.RowDefinitions[3].Height);
        }
        finally
        {
            window.Close();
        }
    }
}
