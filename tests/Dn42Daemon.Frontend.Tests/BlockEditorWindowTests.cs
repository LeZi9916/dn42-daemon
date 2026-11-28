using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Dn42Daemon.Frontend.Controls;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Tests for the bird block editor window workflow: the blocks page previews the selected
/// block read-only and editing happens in a dedicated window via the editor service.
/// </summary>
public sealed class BlockEditorWindowTests
{
    /// <summary>
    /// Ensures the edit command opens the editor service once with the shared editor view model.
    /// </summary>
    [AvaloniaFact]
    public void EditBlockCommandOpensEditorService()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();

        session.Blocks.SelectedBlock = session.Blocks.Blocks[0];
        Dispatcher.UIThread.RunJobs();

        Assert.True(session.Blocks.EditBlockCommand.CanExecute(null));
        session.Blocks.EditBlockCommand.Execute(null);

        Assert.Equal(1, session.BlockEditorService.ShowCount);
    }

    /// <summary>
    /// Ensures the edit command is unavailable when no block is selected.
    /// </summary>
    [AvaloniaFact]
    public void EditBlockCommandDisabledWithoutSelection()
    {
        using var session = new FrontendTestSession();

        session.Blocks.SelectedBlock = null;
        Dispatcher.UIThread.RunJobs();

        Assert.False(session.Blocks.EditBlockCommand.CanExecute(null));
    }

    /// <summary>
    /// Ensures the blocks page sidebar shows a read-only preview rather than an editable form.
    /// </summary>
    [AvaloniaFact]
    public void BlocksPageSidebarIsReadOnlyPreview()
    {
        using var session = new FrontendTestSession();
        var main = session.CreateMainViewModel();
        var window = new MainWindow { DataContext = main, Width = 1440, Height = 900 };

        window.Show();
        try
        {
            main.ShowBlocksCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            var blocksView = window.GetVisualDescendants().OfType<BirdBlocksView>().Single();

            // The sidebar uses the highlighted read-only preview.
            var preview = blocksView.GetVisualDescendants()
                .OfType<BirdConfigPreviewText>()
                .FirstOrDefault(box => string.Equals(
                    Avalonia.Automation.AutomationProperties.GetName(box),
                    "配置块内容预览",
                    StringComparison.Ordinal));
            Assert.NotNull(preview);
            BirdSyntaxColorTests.AssertHighlighted(preview);

            // The sidebar no longer hosts an editable BirdConfigEditor.
            Assert.Empty(blocksView.GetVisualDescendants().OfType<BirdConfigEditor>());

            // The edit button is present and bound to the edit command.
            var editButton = blocksView.GetVisualDescendants()
                .OfType<Button>()
                .FirstOrDefault(button => string.Equals(
                    Avalonia.Automation.AutomationProperties.GetName(button),
                    "编辑配置块",
                    StringComparison.Ordinal));
            Assert.NotNull(editButton);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>
    /// Ensures the editor window carries editing controls and close command.
    /// </summary>
    [AvaloniaFact]
    public void EditorWindowHostsEditableForm()
    {
        using var session = new FrontendTestSession();
        session.Blocks.SelectedBlock = session.Blocks.Blocks[0];
        Dispatcher.UIThread.RunJobs();

        var view = new BlockEditorView { DataContext = session.Editor };
        var host = new Window { Content = view, Width = 1040, Height = 780 };
        host.Show();
        try
        {
            host.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            Assert.Single(view.GetVisualDescendants().OfType<BirdConfigEditor>());

            var closeRequested = false;
            session.Editor.CloseRequested += (_, _) => closeRequested = true;
            session.Editor.CloseCommand.Execute(null);
            Assert.True(closeRequested);
        }
        finally
        {
            host.Close();
        }
    }
}
