using Avalonia.Controls;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views
{
    /// <summary>
    /// Window that displays node Editor.
    /// </summary>
    public partial class NodeEditorWindow : Window
    {
        /// <summary>
        /// Backing field that stores the view Model.
        /// </summary>
        private NodeEditorViewModel? _viewModel;

        /// <summary>
        /// Initializes a new instance of the NodeEditorWindow class.
        /// </summary>
        public NodeEditorWindow()
        {
            InitializeComponent();
            Opened += (_, _) => WindowChrome.ApplyTheme(this);
            ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
            DataContextChanged += OnDataContextChanged;
            Closed += (_, _) => DetachViewModel();
        }

        /// <summary>
        /// Set after the user saved the form. The window itself never touches the project;
        /// the host applies <see cref="Result"/> through <see cref="IProjectService"/>.
        /// </summary>
        public NodeEditorResult? Result { get; private set; }

        /// <summary>
        /// Gets a value indicating whether result is available.
        /// </summary>
        public bool HasResult => Result is not null;

        /// <summary>
        /// Raised when saved occurs.
        /// </summary>
        public event EventHandler? Saved;

        /// <summary>
        /// Performs detach View Model.
        /// </summary>
        private void DetachViewModel()
        {
            if (_viewModel is not null)
            {
                _viewModel.SaveRequested -= OnSaveRequested;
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
                _viewModel.SaveRequested -= OnSaveRequested;
                _viewModel.CloseRequested -= OnCloseRequested;
            }

            _viewModel = DataContext as NodeEditorViewModel;
            if (_viewModel is not null)
            {
                _viewModel.SaveRequested += OnSaveRequested;
                _viewModel.CloseRequested += OnCloseRequested;
            }
        }

        /// <summary>
        /// Handles the save Requested event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnSaveRequested(object? sender, NodeEditorSaveRequestedEventArgs e)
        {
            Result = e.Result;
            Saved?.Invoke(this, EventArgs.Empty);
            Close();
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
