using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Provides the null peer editor service implementation used by tests.
    /// </summary>
    internal sealed class NullPeerEditorService : IPeerEditorService
    {
        /// <summary>
        /// Gets or sets the show count.
        /// </summary>
        public int ShowCount { get; private set; }

        /// <summary>
        /// Performs show async.
        /// </summary>
        /// <param name="viewModel">The view model.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task ShowAsync(PeerEditorViewModel viewModel)
        {
            ShowCount++;
            return Task.CompletedTask;
        }
    }
}
