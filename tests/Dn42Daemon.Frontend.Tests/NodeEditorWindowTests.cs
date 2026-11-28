using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Contains unit tests for node editor window.
/// </summary>
public sealed class NodeEditorWindowTests
{
    /// <summary>
    /// Performs node editor window renders form and preview.
    /// </summary>
    [AvaloniaFact]
    public void NodeEditorWindowRendersFormAndPreview()
    {
        using var session = new FrontendTestSession();
        var configuration = session.Service.Snapshot!.Nodes.Values.First();
        var viewModel = new NodeEditorViewModel();
        viewModel.Load(configuration, configuration.Identity, session.Service.Snapshot, sshProfile: new ConnectionProfileModel
        {
            NodeName = configuration.Name,
            SshHost = "approved.example",
            SshUser = "operator",
            SshHostKeyFingerprint = FleetConnectionTests.HostPin,
            SshPrivateKeyPath = "/fixture/local-key"
        });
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
            viewModel.SelectedEditorTab = 1;
            UpdateLayout(window);

            var input = window.GetVisualDescendants().OfType<TextBox>().Where(textbox => textbox.IsEffectivelyVisible).ToArray();
            Assert.Contains(input, textbox => textbox.Text == "approved.example");
            Assert.Contains(input, textbox => textbox.Text == "/fixture/local-key");
            Assert.All(input, textbox => Assert.Equal(default, textbox.PasswordChar));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Performs update layout.
    /// </summary>
    /// <param name="window">The window.</param>
    private static void UpdateLayout(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
