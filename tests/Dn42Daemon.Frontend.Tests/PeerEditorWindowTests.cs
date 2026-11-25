using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for peer editor window.
    /// </summary>
    public sealed class PeerEditorWindowTests
    {
        /// <summary>
        /// Performs peer editor window renders form and protocol preview.
        /// </summary>
        [AvaloniaFact]
        public void PeerEditorWindowRendersFormAndProtocolPreview()
        {
            using var session = new FrontendTestSession();
            session.Peers.AddPeerCommand.Execute(null);

            var window = new PeerEditorWindow
            {
                DataContext = session.Peers.Editor
            };

            window.Show();
            try
            {
                window.UpdateLayout();
                var textBoxes = window.GetVisualDescendants().OfType<TextBox>().ToList();
                Assert.True(textBoxes.Count > 2);
                Assert.Contains(
                    textBoxes,
                    textBox => textBox.IsReadOnly &&
                               textBox.Text is not null &&
                               textBox.Text.Contains("protocol bgp", StringComparison.Ordinal));
                Assert.Contains(
                    window.GetVisualDescendants().OfType<TextBlock>(),
                    textBlock => textBlock.Text is "生成的 protocol");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Performs fleet view renders configured columns without binding errors.
        /// </summary>
        [AvaloniaFact]
        public void FleetViewRendersConfiguredColumnsWithoutBindingErrors()
        {
            using var session = new FrontendTestSession();
            var view = new FleetView { DataContext = session.Fleet };
            var window = new Window { Content = view, Width = 1280, Height = 720 };

            window.Show();
            try
            {
                window.UpdateLayout();
                var node = session.Fleet.SelectedNode!;
                Assert.Equal(session.Fleet.VisibleColumns.Count, node.Cells.Count);

                session.Fleet.Columns.Single(
                    column => string.Equals(
                        column.Id,
                        NodeListColumnViewModel.Ipv6ColumnId,
                        StringComparison.Ordinal)).IsVisible = true;
                session.Fleet.AddCustomColumnCommand.Execute(null);
                session.Fleet.CustomColumns.Single().Template = "{{OWNIP}}";
                window.UpdateLayout();

                Assert.Equal(session.Fleet.VisibleColumns.Count, node.Cells.Count);
                Assert.Contains(
                    window.GetVisualDescendants().OfType<TextBlock>(),
                    textBlock => textBlock.Text is "节点");
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Performs column settings flyout binds to the fleet view model.
        /// </summary>
        [AvaloniaFact]
        public void ColumnSettingsFlyoutBindsToTheFleetViewModel()
        {
            using var session = new FrontendTestSession();
            var view = new FleetView { DataContext = session.Fleet };
            var window = new Window { Content = view, Width = 1440, Height = 900 };

            window.Show();
            try
            {
                window.UpdateLayout();
                var button = window.GetVisualDescendants()
                    .OfType<Button>()
                    .First(candidate => candidate.Flyout is Flyout);
                var flyout = (Flyout)button.Flyout!;
                flyout.ShowAt(button);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.NotNull(flyout.Content);
                Assert.Same(session.Fleet, ((Control)flyout.Content!).DataContext);
            }
            finally
            {
                window.Close();
            }
        }

        /// <summary>
        /// Performs node variables view lets identity rows be edited.
        /// </summary>
        [AvaloniaFact]
        public void NodeVariablesViewLetsIdentityRowsBeEdited()
        {
            using var session = new FrontendTestSession();
            var view = new NodeVariablesView { DataContext = session.Variables };
            var window = new Window { Content = view, Width = 1280, Height = 720 };

            window.Show();
            try
            {
                window.UpdateLayout();
                var editable = window.GetVisualDescendants()
                    .OfType<TextBox>()
                    .Where(textBox => !textBox.IsReadOnly)
                    .ToList();
                Assert.NotEmpty(editable);
                Assert.Contains(
                    session.Variables.Variables,
                    row => row.IsIdentity && row.IsEditable);
            }
            finally
            {
                window.Close();
            }
        }
    }
}
