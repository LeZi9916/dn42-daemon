using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.Services
{
    public sealed class PeerEditorService : IPeerEditorService
    {
        public async Task ShowAsync(PeerEditorViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);
            var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            if (owner is null)
            {
                return;
            }

            var window = new PeerEditorWindow
            {
                DataContext = viewModel
            };
            await window.ShowDialog(owner);
        }
    }
}
