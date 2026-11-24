using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class MainWindowSmokeTests
    {
        [AvaloniaFact]
        public void MainWindowRendersShellAndNavigates()
        {
            using var session = new FrontendTestSession();
            var main = session.CreateMainViewModel();

            var window = new MainWindow
            {
                DataContext = main
            };

            window.Show();
            try
            {
                Assert.True(window.IsVisible);
                Assert.NotNull(window.Background);
                Assert.Equal("dn42", main.ProjectName);
                Assert.True(main.IsConnected);

                var projectNameText = window.FindControl<TextBlock>("ProjectNameText");
                Assert.NotNull(projectNameText);
                Assert.Equal("dn42", projectNameText!.Text);

                var card = window.GetVisualDescendants()
                    .OfType<Border>()
                    .FirstOrDefault(border => border.Classes.Contains("card"));
                Assert.NotNull(card);
                Assert.NotNull(card!.Background);

                var fleetNav = window.FindControl<Button>("FleetNav");
                var blocksNav = window.FindControl<Button>("BlocksNav");
                var pushNav = window.FindControl<Button>("PushNav");
                var statusNav = window.FindControl<Button>("StatusNav");
                var connectionNav = window.FindControl<Button>("ConnectionNav");
                var settingsNav = window.FindControl<Button>("SettingsNav");
                Assert.NotNull(fleetNav);
                Assert.NotNull(blocksNav);
                Assert.NotNull(pushNav);
                Assert.NotNull(statusNav);
                Assert.NotNull(connectionNav);
                Assert.NotNull(settingsNav);
                Assert.Contains("active", fleetNav!.Classes);
                Assert.DoesNotContain("active", blocksNav!.Classes);
                Assert.True(pushNav!.IsEnabled);
                Assert.True(statusNav!.IsEnabled);

                var content = window.FindControl<ContentControl>("MainContent");
                Assert.NotNull(content);
                Assert.IsType<FleetViewModel>(content!.Content);
                window.UpdateLayout();
                Assert.IsType<FleetView>(content.Presenter?.Child);

                main.ShowBlocksCommand.Execute(null);
                Assert.IsType<BirdBlocksViewModel>(content.Content);
                window.UpdateLayout();
                Assert.IsType<BirdBlocksView>(content.Presenter?.Child);
                Assert.Contains("active", blocksNav.Classes);
                Assert.DoesNotContain("active", fleetNav.Classes);

                main.ShowPushCommand.Execute(null);
                Assert.IsType<PushViewModel>(content.Content);
                window.UpdateLayout();
                Assert.IsType<PushView>(content.Presenter?.Child);
                Assert.Contains("active", pushNav.Classes);

                main.ShowStatusCommand.Execute(null);
                Assert.IsType<StatusViewModel>(content.Content);
                window.UpdateLayout();
                Assert.IsType<StatusView>(content.Presenter?.Child);
                Assert.Contains("active", statusNav.Classes);

                main.ShowConnectionCommand.Execute(null);
                Assert.IsType<ConnectionViewModel>(content.Content);
                window.UpdateLayout();
                Assert.IsType<ConnectionView>(content.Presenter?.Child);
                Assert.Contains("active", connectionNav.Classes);

                main.ShowSettingsCommand.Execute(null);
                Assert.IsType<SettingsViewModel>(content.Content);
                window.UpdateLayout();
                Assert.IsType<SettingsView>(content.Presenter?.Child);
                Assert.Contains("active", settingsNav.Classes);

                main.ShowFleetCommand.Execute(null);
                Assert.IsType<FleetViewModel>(content.Content);
                window.UpdateLayout();
                Assert.IsType<FleetView>(content.Presenter?.Child);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void ConnectedPagesAreDisabledWithoutConnection()
        {
            using var session = new FrontendTestSession();
            session.Connection.DisconnectAsync().GetAwaiter().GetResult();
            var main = session.CreateMainViewModel();

            Assert.False(main.IsConnected);
            Assert.False(main.ShowPushCommand.CanExecute(null));
            Assert.False(main.ShowStatusCommand.CanExecute(null));

            var window = new MainWindow
            {
                DataContext = main
            };

            window.Show();
            try
            {
                window.UpdateLayout();
                var pushNav = window.FindControl<Button>("PushNav");
                var statusNav = window.FindControl<Button>("StatusNav");
                var connectionNav = window.FindControl<Button>("ConnectionNav");
                Assert.NotNull(pushNav);
                Assert.NotNull(statusNav);
                Assert.NotNull(connectionNav);
                Assert.False(pushNav!.IsEnabled);
                Assert.False(statusNav!.IsEnabled);
                Assert.True(connectionNav!.IsEnabled);
            }
            finally
            {
                window.Close();
            }
        }
    }
}
