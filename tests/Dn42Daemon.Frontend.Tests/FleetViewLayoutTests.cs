using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Layout-level checks for the fleet node list: narrow windows must scroll the table instead of
    /// crushing the node name, and the identity panel only stays open when both fit side by side.
    /// </summary>
    public sealed class FleetViewLayoutTests
    {
        /// <summary>
        /// Performs narrow window hides detail panel and keeps table width.
        /// </summary>
        [AvaloniaFact]
        public void NarrowWindowHidesDetailPanelAndKeepsTableWidth()
        {
            using var session = new FrontendTestSession();
            var main = session.CreateMainViewModel();
            var window = new MainWindow { DataContext = main, Width = 1280, Height = 860 };

            window.Show();
            try
            {
                main.ShowFleetCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var fleetView = window.GetVisualDescendants().OfType<FleetView>().Single();
                var header = fleetView.FindControl<ScrollViewer>("NodeTableHeaderScroll");
                var body = fleetView.FindControl<ScrollViewer>("NodeTableBodyScroll");
                Assert.NotNull(header);
                Assert.NotNull(body);

                Assert.False(main.Fleet.IsDetailVisible);
                Assert.Equal(
                    Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                    body!.HorizontalScrollBarVisibility);
                Assert.True(
                    body.Extent.Width + 1 >= main.Fleet.TableContentWidth,
                    $"extent {body.Extent.Width} < table width {main.Fleet.TableContentWidth}");
                Assert.True(
                    body.Extent.Width <= body.Viewport.Width + 1,
                    $"default layout should fit: extent {body.Extent.Width} viewport {body.Viewport.Width}");
                Assert.Equal(header!.Extent.Width, body.Extent.Width, 0);

                // Widening the name column past the viewport must scroll, not shrink, the columns.
                main.Fleet.SetNameColumnWidth(NodeListColumnViewModel.MaxNameColumnWidth);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.True(main.Fleet.IsTableOverflowing);
                Assert.True(
                    body.Extent.Width > body.Viewport.Width,
                    $"expected horizontal overflow: extent {body.Extent.Width} viewport {body.Viewport.Width}");
                Assert.True(main.Fleet.NameColumnWidth >= NodeListColumnViewModel.MaxNameColumnWidth);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Performs wide window shows detail panel without overflow.
        /// </summary>
        [AvaloniaFact]
        public void WideWindowShowsDetailPanelWithoutOverflow()
        {
            using var session = new FrontendTestSession();
            var main = session.CreateMainViewModel();
            var window = new MainWindow { DataContext = main, Width = 1920, Height = 900 };

            window.Show();
            try
            {
                main.ShowFleetCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                var fleetView = window.GetVisualDescendants().OfType<FleetView>().Single();
                var header = fleetView.FindControl<ScrollViewer>("NodeTableHeaderScroll");
                var body = fleetView.FindControl<ScrollViewer>("NodeTableBodyScroll");
                Assert.NotNull(header);
                Assert.NotNull(body);

                Assert.True(main.Fleet.IsDetailVisible);
                Assert.False(main.Fleet.IsTableOverflowing);
                Assert.True(
                    body!.Extent.Width <= body.Viewport.Width + 1,
                    $"wide layout should fit: extent {body.Extent.Width} viewport {body.Viewport.Width}");
                // Header and rows share one width, otherwise right-aligned cells would drift.
                Assert.Equal(header!.Extent.Width, body.Extent.Width, 0);
            }
            finally
            {
                window.Close();
            }
        }
    }
}
