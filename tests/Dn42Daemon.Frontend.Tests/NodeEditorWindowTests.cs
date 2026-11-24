using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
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
    }
}
