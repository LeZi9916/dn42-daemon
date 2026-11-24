using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Tests
{
    internal sealed class NullNodeEditorService : INodeEditorService
    {
        public NodeEditorResult? Result { get; set; }

        public Task<NodeEditorResult?> ShowAsync(NodeEditorViewModel viewModel)
        {
            return Task.FromResult(Result);
        }
    }
}
