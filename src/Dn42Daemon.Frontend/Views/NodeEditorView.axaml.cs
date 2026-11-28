using Avalonia.Controls;
using Avalonia.Interactivity;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views;

/// <summary>
/// View that displays node Editor.
/// </summary>
public partial class NodeEditorView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the NodeEditorView class.
    /// </summary>
    public NodeEditorView()
    {
        InitializeComponent();
    }

    /// <summary>Opens the private key picker on the node editor window.</summary>
    /// <param name="sender">The button associated with the draft.</param>
    /// <param name="args">The click event.</param>
    private async void BrowsePrivateKey(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: SshProfileEditorViewModel draft } ||
            TopLevel.GetTopLevel(this) is not NodeEditorWindow owner)
        {
            return;
        }

        try
        {
            var path = await DialogService.PickFileAsync(owner, "选择本机 SSH 私钥", draft.PrivateKeyPath);
            if (owner.IsVisible && path is not null)
            {
                draft.PrivateKeyPath = path;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (DataContext is NodeEditorViewModel editor)
            {
                editor.StatusMessage = "无法选择私钥文件。";
            }
        }
    }
}
