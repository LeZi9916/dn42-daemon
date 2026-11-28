using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Checks the effective configuration layout in the security workspace.</summary>
public sealed class SecurityViewLayoutTests
{
    /// <summary>Verifies that a populated diagnostics list leaves a readable, reachable configuration preview.</summary>
    /// <param name="width">The desktop window width.</param>
    /// <param name="height">The desktop window height.</param>
    /// <returns>The asynchronous layout test.</returns>
    [AvaloniaTheory]
    [InlineData(1280, 800)]
    [InlineData(1440, 900)]
    public async Task EffectiveConfigurationRemainsReadableWithManyChecks(int width, int height)
    {
        using var session = new FrontendTestSession();
        session.Connection.Diagnostics = new DiagnosticsResponse
        {
            DaemonVersion = "0.2.0",
            Checks = Enumerable.Range(0, 30).Select(index => new DiagnosticCheck
            {
                Id = $"check-{index}",
                Label = $"检查项 {index}",
                Status = DiagnosticStatus.Ok,
                Detail = "/var/lib/dn42-daemon"
            }).ToList()
        };
        session.Connection.DaemonConfig = new DaemonConfigView
        {
            NodeName = "cn1",
            StorageRoot = "/var/lib/" + new string('a', 300),
            NetworkBackend = "ifupdown"
        };
        await session.Security.RunDiagnosticsCommand.ExecuteAsync(null);

        using var main = session.CreateMainViewModel();
        var window = new MainWindow { Width = width, Height = height, DataContext = main };
        window.Show();
        try
        {
            window.FindControl<TransitioningContentControl>("MainContent")!.PageTransition = null;
            main.ShowSecurityCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var view = Assert.Single(window.GetVisualDescendants().OfType<SecurityView>());
            var preview = Assert.Single(view.GetVisualDescendants().OfType<TextBox>());
            Assert.True(preview.IsReadOnly);
            Assert.Equal(session.Security.DaemonConfigText, preview.Text);
            Assert.True(preview.Bounds.Height >= 144, $"Effective configuration height was {preview.Bounds.Height}.");

            var page = view.FindControl<ScrollViewer>("DetailsScrollViewer");
            Assert.NotNull(page);
            Assert.True(page.Extent.Width <= page.Viewport.Width + 1);
            page.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var previewTop = preview.TranslatePoint(new Point(0, 0), page)!.Value.Y;
            Assert.True(previewTop >= -1);
            Assert.True(previewTop + preview.Bounds.Height <= page.Viewport.Height + 1);

            var code = Assert.Single(preview.GetVisualDescendants().OfType<ScrollViewer>());
            Assert.True(code.Extent.Width > code.Viewport.Width);
            Assert.True(code.Extent.Height > code.Viewport.Height);
        }
        finally
        {
            window.Close();
        }
    }
}
