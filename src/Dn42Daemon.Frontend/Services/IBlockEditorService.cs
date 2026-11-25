using Dn42Daemon.Frontend.ViewModels;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Hosts the bird block editor in its own modal window. The blocks page keeps the view model
/// and only observes editor events, so the same editor works in unit tests without a window.
/// </summary>
public interface IBlockEditorService
{
    /// <summary>
    /// Shows the block editor window for the supplied view model.
    /// </summary>
    /// <param name="viewModel">The editor view model.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    Task ShowAsync(BlockEditorViewModel viewModel);
}
