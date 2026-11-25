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
    /// Ensures the sticky header shares the body's horizontal viewport when a vertical scrollbar appears.
    /// </summary>
    [AvaloniaFact]
    public void HeaderStaysAlignedWhenVerticallyScrolled()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 800 };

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

            // Force a vertical scrollbar so the two viewports would otherwise differ in width.
            body!.MaxHeight = 120;
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            body.Offset = new Vector(1, 0);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(body.Viewport.Width, header!.Viewport.Width, 1);

            var maxRight = body.Extent.Width - body.Viewport.Width;
            body.Offset = new Vector(maxRight, 0);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(body.Offset.X, header.Offset.X, 1);
            Assert.Equal(maxRight, body.Offset.X, 1);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Ensures header labels and their data cells share the same left edge for every column.
    /// </summary>
    [AvaloniaFact]
    public void ColumnHeadersAlignWithDataCells()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();
        var window = new MainWindow { DataContext = main, Width = 1280, Height = 800 };

        window.Show();
        try
        {
            main.ShowFleetCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var fleetView = window.GetVisualDescendants().OfType<FleetView>().Single();
            var header = fleetView.FindControl<ScrollViewer>("NodeTableHeaderScroll");
            var listBox = fleetView.FindControl<ListBox>("NodeTable");
            Assert.NotNull(header);
            Assert.NotNull(listBox);

            var headerTh = header!.GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(t => t.Classes.Contains("th") && t.Text != "连接")
                .OrderBy(t => t.TranslatePoint(new Point(0, 0), window)?.X ?? 0)
                .ToList();

            var row = listBox!.GetVisualDescendants()
                .OfType<Border>()
                .FirstOrDefault(b => b.Padding.Left == 16 && b.BorderThickness.Bottom == 1);
            Assert.NotNull(row);

            var nodeName = main.Fleet.Nodes[0].Name;
            var dataCells = row!.GetVisualDescendants()
                .OfType<TextBlock>()
                .Where(t => t.Classes.Contains("mono") || t.Text == nodeName)
                .OrderBy(t => t.TranslatePoint(new Point(0, 0), window)?.X ?? 0)
                .ToList();

            Assert.Equal(6, headerTh.Count);
            Assert.Equal(6, dataCells.Count);

            // Every left-aligned column's header and data must start at the same X.
            for (var i = 0; i < headerTh.Count; i++)
            {
                var headerX = headerTh[i].TranslatePoint(new Point(0, 0), window)!.Value.X;
                var dataX = dataCells[i].TranslatePoint(new Point(0, 0), window)!.Value.X;
                Assert.Equal(headerX, dataX, 1);
            }

            // The "连接" action column is right-aligned; its header must match the button label.
            var headerConnect = header.GetVisualDescendants()
                .OfType<TextBlock>()
                .First(t => t.Classes.Contains("th") && t.Text == "连接");
            var bodyConnect = row.GetVisualDescendants()
                .OfType<TextBlock>()
                .First(t => t.Text == "连接");
            var headerConnectRight = headerConnect.TranslatePoint(new Point(0, 0), window)!.Value.X + headerConnect.Bounds.Width;
            var bodyConnectRight = bodyConnect.TranslatePoint(new Point(0, 0), window)!.Value.X + bodyConnect.Bounds.Width;
            Assert.Equal(headerConnectRight, bodyConnectRight, 1);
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
