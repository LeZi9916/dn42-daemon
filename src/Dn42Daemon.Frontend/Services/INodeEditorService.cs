using Dn42Daemon.Frontend.ViewModels;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.Services
{
    public interface INodeEditorService
    {
        Task<NodeEditorResult?> ShowAsync(NodeEditorViewModel viewModel);
    }
}
