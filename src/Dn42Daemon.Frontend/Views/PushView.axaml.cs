using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views;

/// <summary>
/// View that displays push.
/// </summary>
public partial class PushView : UserControl
{
    /// <summary>
    /// Initializes a new instance of the PushView class.
    /// </summary>
    public PushView()
    {
        InitializeComponent();
    }

    /// <summary>Opens the block for the error row under the pointer.</summary>
    /// <param name="sender">The validation list.</param>
    /// <param name="e">The routed double-tap event.</param>
    private void OnValidationMessageDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is PushViewModel viewModel &&
            e.Source is Visual source &&
            source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is ValidationItem item &&
            viewModel.OpenValidationErrorCommand.CanExecute(item))
        {
            e.Handled = true;
            viewModel.OpenValidationErrorCommand.Execute(item);
        }
    }
}
