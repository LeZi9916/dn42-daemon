using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Service that hosts <see cref="BlockEditorViewModel"/> in a modal editor window.
/// </summary>
public sealed class BlockEditorService : IBlockEditorService
{
    /// <summary>
    /// Shows the block editor window for the supplied view model.
    /// </summary>
    /// <param name="viewModel">The editor view model.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    /// <exception cref="System.ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public async Task ShowAsync(BlockEditorViewModel viewModel)
    {
        System.ArgumentNullException.ThrowIfNull(viewModel);
        var owner = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (owner is null)
        {
            return;
        }

        var window = new BlockEditorWindow
        {
            DataContext = viewModel
        };
        await window.ShowDialog(owner);
    }
}
