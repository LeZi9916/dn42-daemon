using Avalonia.Controls;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views
{
    /// <summary>
    /// Window that displays interface Editor.
    /// </summary>
    public partial class InterfaceEditorWindow : Window
    {
        /// <summary>
        /// Backing field that stores the view Model.
        /// </summary>
        private InterfaceEditorViewModel? _viewModel;

        /// <summary>
        /// Initializes a new instance of the InterfaceEditorWindow class.
        /// </summary>
        public InterfaceEditorWindow()
        {
            InitializeComponent();
            Opened += (_, _) => WindowChrome.ApplyTheme(this);
            ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
            DataContextChanged += OnDataContextChanged;
            Closed += (_, _) => DetachViewModel();
        }

        /// <summary>Set after the operator saved the form; null when the dialog was cancelled.</summary>
        public InterfaceDesired? Result { get; private set; }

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
        private void OnDataContextChanged(object? sender, System.EventArgs e)
        {
            if (_viewModel is not null)
            {
                _viewModel.SaveRequested -= OnSaveRequested;
                _viewModel.CloseRequested -= OnCloseRequested;
            }

            _viewModel = DataContext as InterfaceEditorViewModel;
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
        private void OnSaveRequested(object? sender, System.EventArgs e)
        {
            Result = _viewModel?.BuiltResult;
            Close();
        }

        /// <summary>
        /// Handles the close Requested event or notification.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The event arguments.</param>
        private void OnCloseRequested(object? sender, System.EventArgs e)
        {
            Close();
        }
    }
}
