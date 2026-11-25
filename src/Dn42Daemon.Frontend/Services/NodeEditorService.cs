using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Service that provides node Editor operations.
    /// </summary>
    public sealed class NodeEditorService : INodeEditorService
    {
        /// <summary>
        /// Shows the async.
        /// </summary>
        /// <param name="viewModel">The view Model.</param>
        /// <returns>The resulting task&lt; Node Editor Result&gt;, or `null` when unavailable.</returns>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public async Task<NodeEditorResult?> ShowAsync(NodeEditorViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);
            var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
            if (owner is null)
            {
                return null;
            }

            var window = new NodeEditorWindow
            {
                DataContext = viewModel
            };
            await window.ShowDialog(owner);
            return window.Result;
        }
    }
}
