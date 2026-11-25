using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Tests
{
    internal sealed class NullPeerEditorService : IPeerEditorService
    {
        public int ShowCount { get; private set; }

        public Task ShowAsync(PeerEditorViewModel viewModel)
        {
            ShowCount++;
            return Task.CompletedTask;
        }
    }
}
