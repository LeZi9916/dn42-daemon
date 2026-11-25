using Avalonia.Controls;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Views
{
    public partial class TunnelEditorWindow : Window
    {
        private TunnelEditorViewModel? _viewModel;

        public TunnelEditorWindow()
        {
            InitializeComponent();
            Opened += (_, _) => WindowChrome.ApplyTheme(this);
            ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
            DataContextChanged += OnDataContextChanged;
            Closed += (_, _) => DetachViewModel();
        }

        /// <summary>Set after the operator saved the form; null when the dialog was cancelled.</summary>
        public TunnelDesired? Result { get; private set; }

        private void DetachViewModel()
        {
            if (_viewModel is not null)
            {
                _viewModel.SaveRequested -= OnSaveRequested;
                _viewModel.CloseRequested -= OnCloseRequested;
                _viewModel = null;
            }
        }

        private void OnDataContextChanged(object? sender, System.EventArgs e)
        {
            if (_viewModel is not null)
            {
                _viewModel.SaveRequested -= OnSaveRequested;
                _viewModel.CloseRequested -= OnCloseRequested;
            }

            _viewModel = DataContext as TunnelEditorViewModel;
            if (_viewModel is not null)
            {
                _viewModel.SaveRequested += OnSaveRequested;
                _viewModel.CloseRequested += OnCloseRequested;
            }
        }

        private void OnSaveRequested(object? sender, System.EventArgs e)
        {
            Result = _viewModel?.BuiltResult;
            Close();
        }

        private void OnCloseRequested(object? sender, System.EventArgs e)
        {
            Close();
        }
    }
}
