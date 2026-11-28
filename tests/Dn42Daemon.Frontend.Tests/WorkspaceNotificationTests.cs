using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Verifies transient and persistent feedback in the workspace sidebar.</summary>
public sealed class WorkspaceNotificationTests
{
    /// <summary>Verifies that the host has three slots and dismisses or promotes cards in place.</summary>
    /// <returns>The notification behavior test.</returns>
    [AvaloniaFact]
    public async Task DuplicateCardsCoalesceAndTimedCardsExpire()
    {
        using var center = new NotificationCenter();
        center.Publish("设置", "已保存设置", NotificationSeverity.Success);
        center.Publish("设置", "已保存设置", NotificationSeverity.Success);
        var success = Assert.Single(center.Visible);

        center.Publish("节点集群", "请补全配置", NotificationSeverity.Warning);
        center.Publish("SSH 连接", "无法连接", NotificationSeverity.Error);
        center.Publish("推送部署", "等待确认", NotificationSeverity.Warning);
        center.Publish("推送部署", "等待确认", NotificationSeverity.Warning);
        Assert.Equal(3, center.Visible.Count);

        center.Visible[1].DismissCommand.Execute(null);
        Assert.Equal(3, center.Visible.Count);
        Assert.DoesNotContain(center.Visible, item => item.Source == "节点集群");
        Assert.Single(center.Visible, item => item.Source == "推送部署");

        var cancellationToken = TestContext.Current.CancellationToken;
        await Task.Delay(TimeSpan.FromSeconds(5.2), cancellationToken);
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(success, center.Visible);
        Assert.Equal(2, center.Visible.Count);
        center.Visible[0].DismissCommand.Execute(null);
        Assert.Single(center.Visible);
    }

    /// <summary>Checks the sidebar overlay, unchanged page bounds and intact confirmation controls.</summary>
    /// <param name="width">The logical desktop width.</param>
    /// <param name="height">The logical desktop height.</param>
    /// <param name="dark">Whether to request the dark Fluent theme.</param>
    /// <returns>The workspace layout test.</returns>
    [AvaloniaTheory]
    [InlineData(1280, 800, false)]
    [InlineData(1280, 800, true)]
    [InlineData(1440, 900, false)]
    [InlineData(1440, 900, true)]
    [InlineData(1920, 1080, false)]
    [InlineData(1920, 1080, true)]
    public async Task NotificationOverlayDoesNotMoveWorkspaceOrTakeFocus(int width, int height, bool dark)
    {
        using var session = new FrontendTestSession();
        using var main = session.CreateMainViewModel();
        var window = new MainWindow
        {
            Width = width,
            Height = height,
            RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light,
            DataContext = main
        };
        window.Show();
        try
        {
            main.ShowPushCommand.Execute(null);
            UpdateLayout(window);
            var host = window.FindControl<ItemsControl>("SidebarNotifications")!;
            var sidebar = window.FindControl<Border>("NavigationSidebar")!;
            var content = window.FindControl<TransitioningContentControl>("MainContent")!;
            Assert.True(window.FindControl<Button>("PushNav")!.Focus());
            var focused = window.FocusManager!.GetFocusedElement();
            var initialBounds = content.Bounds;
            Assert.Equal(sidebar.Bounds.Right, host.Bounds.Left, 1);
            Assert.Equal(width < 1440, window.Classes.Contains("compact"));

            main.Notifications.Publish("SSH 连接", "已连接 cn1。", NotificationSeverity.Success);
            UpdateLayout(window);
            Assert.Equal(initialBounds, content.Bounds);
            Assert.Same(focused, window.FocusManager.GetFocusedElement());
            Assert.Single(host.GetVisualDescendants().OfType<Border>(), card => card.Classes.Contains("notificationCard"));

            session.Connection.State = FakeDaemonConnection.CreateState("cn1", 4);
            session.Connection.ApplyOperation = FakeDaemonConnection.CreateOperation(
                "op-2",
                OperationState.AwaitingConfirmation,
                new ApplyResult
                {
                    OperationId = "op-2",
                    Changed = true,
                    Pending = new PendingConfirmation
                    {
                        OperationId = "op-2",
                        Deadline = DateTimeOffset.UtcNow.AddMinutes(2),
                        Summary = "确认测试"
                    }
                });
            await main.Push.PullStateCommand.ExecuteAsync(null);
            await main.Push.ApplyCommand.ExecuteAsync(null);
            UpdateLayout(window);

            var push = content.GetVisualDescendants().OfType<PushView>().Single();
            Assert.Contains(push.GetVisualDescendants().OfType<TextBlock>(), text =>
                text.IsEffectivelyVisible && text.Text == main.Push.CountdownText);
            var confirmation = push.GetVisualDescendants().OfType<Button>().First(button =>
                button.IsEffectivelyVisible && ReferenceEquals(button.Command, main.Push.ConfirmCommand));
            Assert.True(confirmation.IsEnabled);
            Assert.Contains(push.GetVisualDescendants().OfType<Button>(), button =>
                button.IsEffectivelyVisible && button.IsEnabled && ReferenceEquals(button.Command, main.Push.RollbackCommand));
            Assert.True(confirmation.TranslatePoint(new Point(0, 0), window)?.X > host.TranslatePoint(new Point(host.Bounds.Width, 0), window)?.X);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Processes pending style and layout work after publication or navigation.</summary>
    /// <param name="window">The window under test.</param>
    private static void UpdateLayout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
