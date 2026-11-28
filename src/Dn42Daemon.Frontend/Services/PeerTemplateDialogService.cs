using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;

namespace Dn42Daemon.Frontend.Services;

/// <summary>Hosts template authoring and linked peer drafts in the same modal window.</summary>
public class PeerTemplateDialogService
{
    /// <summary>Shows a draft with the main desktop window as its owner.</summary>
    /// <param name="editor">The draft being edited.</param>
    /// <param name="title">The dialog title.</param>
    /// <returns>A task that completes when the editor closes.</returns>
    public virtual async Task ShowAsync(PeerTemplateDialogViewModel editor, string title)
    {
        var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (owner is null)
        {
            return;
        }

        var window = new PeerTemplateDialog { DataContext = editor, Title = title };
        void CloseEditor(object? sender, EventArgs args) => window.Close();
        editor.CloseRequested += CloseEditor;
        try
        {
            await window.ShowDialog(owner);
        }
        finally
        {
            editor.CloseRequested -= CloseEditor;
        }
    }
}
