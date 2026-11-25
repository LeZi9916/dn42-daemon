using Dn42Daemon.Frontend.ViewModels;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Hosts the peer editor in its own modal window. The peer page keeps the view model and only
    /// observes the editor events, so the same editor works in unit tests without a window.
    /// </summary>
    public interface IPeerEditorService
    {
        Task ShowAsync(PeerEditorViewModel viewModel);
    }
}
