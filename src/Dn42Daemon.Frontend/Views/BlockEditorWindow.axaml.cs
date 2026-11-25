using Avalonia.Controls;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views;

/// <summary>
/// Window that hosts the bird block editor.
/// </summary>
public partial class BlockEditorWindow : Window
{
    /// <summary>
    /// Backing field that stores the view model.
    /// </summary>
    private BlockEditorViewModel? _viewModel;

    /// <summary>
    /// Initializes a new instance of the <see cref="BlockEditorWindow"/> class.
    /// </summary>
    public BlockEditorWindow()
    {
        InitializeComponent();
        Opened += (_, _) => WindowChrome.ApplyTheme(this);
        ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
        DataContextChanged += OnDataContextChanged;
        Closed += (_, _) => DetachViewModel();
    }

    /// <summary>
    /// Detaches the view model events when the window is closed.
    /// </summary>
    private void DetachViewModel()
    {
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
            _viewModel = null;
        }
    }

    /// <summary>
    /// Handles the data context changed event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnDataContextChanged(object? sender, System.EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested -= OnCloseRequested;
        }

        _viewModel = DataContext as BlockEditorViewModel;
        if (_viewModel is not null)
        {
            _viewModel.CloseRequested += OnCloseRequested;
        }
    }

    /// <summary>
    /// Handles the close requested event or notification.
    /// </summary>
    /// <param name="sender">The source of the event.</param>
    /// <param name="e">The event arguments.</param>
    private void OnCloseRequested(object? sender, System.EventArgs e)
    {
        Close();
    }
}
