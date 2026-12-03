using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Test double for the modal network editors. Tests set <see cref="InterfaceResult"/> or
/// <see cref="TunnelResult"/> to simulate the operator accepting the dialog.
/// </summary>
internal sealed class NullResourceEditorService : IResourceEditorService
{
    /// <summary>
    /// Gets or sets the interface result.
    /// </summary>
    public InterfaceDesired? InterfaceResult { get; set; }

    /// <summary>
    /// Gets or sets the tunnel result.
    /// </summary>
    public TunnelDesired? TunnelResult { get; set; }

    /// <summary>
    /// Gets or sets the interface shown.
    /// </summary>
    public int InterfaceShown { get; private set; }

    /// <summary>
    /// Gets or sets the tunnel shown.
    /// </summary>
    public int TunnelShown { get; private set; }

    /// <summary>Gets the most recent details snapshot passed to the dialog service.</summary>
    public NetworkResourceDetailsViewModel? Details { get; private set; }

    /// <summary>Gets or sets the interaction to run when the WireGuard key manager opens.</summary>
    public Action<WireGuardKeysViewModel>? ManageWireGuardKeys { get; set; }

    /// <inheritdoc />
    public Task ShowWireGuardKeysAsync(WireGuardKeysViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ManageWireGuardKeys?.Invoke(viewModel);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ShowDetailsAsync(NetworkResourceDetailsViewModel details)
    {
        ArgumentNullException.ThrowIfNull(details);
        Details = details;
        return Task.CompletedTask;
    }

    /// <summary>
    /// Performs show interface async.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task<InterfaceDesired?> ShowInterfaceAsync(InterfaceEditorViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        InterfaceShown++;
        return Task.FromResult(InterfaceResult);
    }

    /// <summary>
    /// Performs show tunnel async.
    /// </summary>
    /// <param name="viewModel">The view model.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task<TunnelDesired?> ShowTunnelAsync(TunnelEditorViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        TunnelShown++;
        return Task.FromResult(TunnelResult);
    }
}
