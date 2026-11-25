using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class NodeEditorWindowTests
    {
        [AvaloniaFact]
        public void NodeEditorWindowRendersFormAndPreview()
        {
            using var session = new FrontendTestSession();
            var configuration = session.Service.Snapshot!.Nodes.Values.First();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(configuration, configuration.Identity, configuration.Connection, session.Settings, session.Service.Snapshot);
            Assert.Equal(configuration.Name, viewModel.NodeName);

            var window = new NodeEditorWindow
            {
                DataContext = viewModel
            };

            window.Show();
            try
            {
                window.UpdateLayout();
                Assert.Contains(window.GetVisualDescendants(), visual => visual is TextBox);
                Assert.Contains(window.GetVisualDescendants(), visual => visual is TabControl);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void PortFieldsOnlyShowWhileTheSshTunnelIsEnabled()
        {
            using var session = new FrontendTestSession();
            var configuration = session.Service.Snapshot!.Nodes.Values.First();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(configuration, configuration.Identity, configuration.Connection, session.Settings, session.Service.Snapshot);
            viewModel.UseSshTunnel = false;

            var window = new NodeEditorWindow
            {
                DataContext = viewModel
            };

            window.Show();
            try
            {
                UpdateLayout(window);

                var view = window.GetVisualDescendants().OfType<NodeEditorView>().Single();
                var sshPort = view.FindControl<TextBox>("SshPortBox");
                var remotePort = view.FindControl<TextBox>("RemotePortBox");
                Assert.NotNull(sshPort);
                Assert.NotNull(remotePort);

                // Direct connections keep the port values but must not show the tunnel-only fields.
                Assert.False(sshPort!.IsEffectivelyVisible);
                Assert.False(remotePort!.IsEffectivelyVisible);

                viewModel.UseSshTunnel = true;
                UpdateLayout(window);

                Assert.True(sshPort.IsEffectivelyVisible);
                Assert.True(remotePort.IsEffectivelyVisible);

                viewModel.UseSshTunnel = false;
                UpdateLayout(window);

                Assert.False(sshPort.IsEffectivelyVisible);
                Assert.False(remotePort.IsEffectivelyVisible);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void ClientIdentityFieldsFollowTheAuthenticationMethod()
        {
            using var session = new FrontendTestSession();
            var configuration = session.Service.Snapshot!.Nodes.Values.First();
            var viewModel = new NodeEditorViewModel();
            viewModel.Load(configuration, configuration.Identity, configuration.Connection, session.Settings, session.Service.Snapshot);
            viewModel.SelectedAuthMethod = AuthMethodOption.Find(AuthenticationMethod.OpenPgp);

            var window = new NodeEditorWindow
            {
                DataContext = viewModel
            };

            window.Show();
            try
            {
                UpdateLayout(window);

                var view = window.GetVisualDescendants().OfType<NodeEditorView>().Single();
                var pgpGroup = view.FindControl<StackPanel>("PgpIdentityGroup");
                var sshGroup = view.FindControl<StackPanel>("SshIdentityGroup");
                Assert.NotNull(pgpGroup);
                Assert.NotNull(sshGroup);

                // The daemon identity pin is verified on every handshake, so it stays visible for both
                // authentication methods; only the client credentials follow the selected method.
                var fingerprintBox = window.GetVisualDescendants()
                    .OfType<TextBox>()
                    .Single(box => AutomationProperties.GetName(box) == "固定 PGP 指纹");
                Assert.True(fingerprintBox.IsEffectivelyVisible);

                Assert.True(pgpGroup!.IsEffectivelyVisible);
                Assert.False(sshGroup!.IsEffectivelyVisible);

                viewModel.SelectedAuthMethod = AuthMethodOption.Find(AuthenticationMethod.Ssh);
                UpdateLayout(window);

                Assert.True(fingerprintBox.IsEffectivelyVisible);
                Assert.False(pgpGroup.IsEffectivelyVisible);
                Assert.True(sshGroup.IsEffectivelyVisible);

                viewModel.SelectedAuthMethod = AuthMethodOption.Find(AuthenticationMethod.OpenPgp);
                UpdateLayout(window);

                Assert.True(pgpGroup.IsEffectivelyVisible);
                Assert.False(sshGroup.IsEffectivelyVisible);
            }
            finally
            {
                window.Close();
            }
        }

        private static void UpdateLayout(Window window)
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
    }
}
