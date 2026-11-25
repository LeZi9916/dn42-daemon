using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Shows the modal interface/tunnel editors. Kept behind an interface so view-model tests can
    /// supply their own result without creating windows.
    /// </summary>
    public interface IResourceEditorService
    {
        /// <summary>Returns the edited interface, or null when the operator cancelled.</summary>
        Task<InterfaceDesired?> ShowInterfaceAsync(InterfaceEditorViewModel viewModel);

        /// <summary>Returns the edited tunnel, or null when the operator cancelled.</summary>
        Task<TunnelDesired?> ShowTunnelAsync(TunnelEditorViewModel viewModel);
    }
}
