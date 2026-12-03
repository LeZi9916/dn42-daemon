using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Provides the null block editor service implementation used by tests.
/// </summary>
internal sealed class NullBlockEditorService : IBlockEditorService
{
    /// <summary>
    /// Gets the show count.
    /// </summary>
    public int ShowCount { get; private set; }

    /// <summary>Gets or sets the interaction to run while the block editor is open.</summary>
    public Action<BlockEditorViewModel>? OnShow { get; set; }

    /// <summary>
    /// Performs show async.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task ShowAsync(BlockEditorViewModel viewModel)
    {
        ShowCount++;
        OnShow?.Invoke(viewModel);
        return Task.CompletedTask;
    }
}
