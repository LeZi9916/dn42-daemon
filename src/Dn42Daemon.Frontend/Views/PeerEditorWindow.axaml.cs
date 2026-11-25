using Avalonia.Controls;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views
{
    /// <summary>
    /// Window that displays peer Editor.
    /// </summary>
    public partial class PeerEditorWindow : Window
    {
        /// <summary>
        /// Backing field that stores the view Model.
        /// </summary>
        private PeerEditorViewModel? _viewModel;

        /// <summary>
        /// Initializes a new instance of the PeerEditorWindow class.
        /// </summary>
        public PeerEditorWindow()
        {
            InitializeComponent();
            Opened += (_, _) => WindowChrome.ApplyTheme(this);
            ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
            DataContextChanged += OnDataContextChanged;
            Closed += (_, _) => DetachViewModel();
        }

        /// <summary>
        /// Performs detach View Model.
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
        /// Handles the data Context Changed event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnDataContextChanged(object? sender, EventArgs e)
        {
            if (_viewModel is not null)
            {
                _viewModel.CloseRequested -= OnCloseRequested;
            }

            _viewModel = DataContext as PeerEditorViewModel;
            if (_viewModel is not null)
            {
                _viewModel.CloseRequested += OnCloseRequested;
            }
        }

        /// <summary>
        /// Handles the close Requested event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnCloseRequested(object? sender, EventArgs e)
        {
            Close();
        }
    }
}
