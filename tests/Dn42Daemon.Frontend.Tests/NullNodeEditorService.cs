using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Tests
{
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
        public Task<NodeEditorResult?> ShowAsync(NodeEditorViewModel viewModel)
        {
            return Task.FromResult(Result);
        }
    }
}
