using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Provides the null node editor service implementation used by tests.
/// </summary>
internal sealed class NullNodeEditorService : INodeEditorService
{
    /// <summary>
    /// Gets or sets the result.
    /// </summary>
    public NodeEditorResult? Result { get; set; }

    /// <summary>
    /// Performs show async.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public async Task<NodeEditorResult?> ShowAsync(NodeEditorViewModel viewModel)
    {
        if (InteractAsync is { } interact)
        {
            return await interact(viewModel);
        }

        if (Result is { } result && viewModel.CommitEditAsync is { } commit)
        {
            await commit(result, null);
        }

        return Result;
    }

    /// <summary>Gets or sets the test interaction that simulates an open editor.</summary>
    public Func<NodeEditorViewModel, Task<NodeEditorResult?>>? InteractAsync { get; set; }
}
