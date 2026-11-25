using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.Services
{
    public sealed class ResourceEditorService : IResourceEditorService
    {
        public async Task<InterfaceDesired?> ShowInterfaceAsync(InterfaceEditorViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);
            var owner = GetOwner();
            if (owner is null)
            {
                return null;
            }

            var window = new InterfaceEditorWindow
            {
                DataContext = viewModel
            };
            await window.ShowDialog(owner);
            return window.Result;
        }

        public async Task<TunnelDesired?> ShowTunnelAsync(TunnelEditorViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);
            var owner = GetOwner();
            if (owner is null)
            {
                return null;
            }

            var window = new TunnelEditorWindow
            {
                DataContext = viewModel
            };
            await window.ShowDialog(owner);
            return window.Result;
        }

        private static Window? GetOwner()
        {
            return (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        }
    }
}
