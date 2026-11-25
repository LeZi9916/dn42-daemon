using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Service that provides peer Editor operations.
    /// </summary>
    public sealed class PeerEditorService : IPeerEditorService
    {
        /// <summary>
        /// Shows the async.
        /// </summary>
        /// <param name="viewModel">The view Model.</param>
        /// <returns>The task.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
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
