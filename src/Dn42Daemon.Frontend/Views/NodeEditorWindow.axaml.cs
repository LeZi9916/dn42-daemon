using Avalonia.Controls;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views
{
    public partial class NodeEditorWindow : Window
    {
        private NodeEditorViewModel? _viewModel;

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

        public bool HasResult => Result is not null;

        public event EventHandler? Saved;

        private void DetachViewModel()
        {
            if (_viewModel is not null)
            {
                _viewModel.SaveRequested -= OnSaveRequested;
                _viewModel.CloseRequested -= OnCloseRequested;
                _viewModel = null;
            }
        }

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

        private void OnSaveRequested(object? sender, NodeEditorSaveRequestedEventArgs e)
        {
            Result = e.Result;
            Saved?.Invoke(this, EventArgs.Empty);
            Close();
        }

        private void OnCloseRequested(object? sender, EventArgs e)
        {
            Close();
        }
    }
}
