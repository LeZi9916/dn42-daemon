using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Shows modal interface and tunnel windows. Kept behind an interface so view-model tests can
/// supply their own result without creating windows.
/// </summary>
public interface IResourceEditorService
{
    /// <summary>Returns the edited interface, or null when the operator cancelled.</summary>
    Task<InterfaceDesired?> ShowInterfaceAsync(InterfaceEditorViewModel viewModel);

    /// <summary>Returns the edited tunnel, or null when the operator cancelled.</summary>
    Task<TunnelDesired?> ShowTunnelAsync(TunnelEditorViewModel viewModel);

    /// <summary>Shows the live resource snapshot in a read-only window.</summary>
    /// <param name="details">The snapshot to display.</param>
    /// <returns>A task that completes when the window closes or no owner is available.</returns>
    /// <exception cref="ArgumentNullException">The details are null.</exception>
    Task ShowDetailsAsync(NetworkResourceDetailsViewModel details);
}
