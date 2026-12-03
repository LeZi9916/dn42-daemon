using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Dn42Daemon.Frontend.Views;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Service that provides resource Editor operations.
/// </summary>
public sealed class ResourceEditorService : IResourceEditorService
{
    /// <summary>
    /// Shows the interface Async.
    /// </summary>
    /// <param name="viewModel">The view Model.</param>
    /// <returns>The resulting task&lt; Interface Desired&gt;, or `null` when unavailable.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public async Task<InterfaceDesired?> ShowInterfaceAsync(InterfaceEditorViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        var owner = GetOwner();
        if (owner is null)
        {
            return null;
        }

        var window = new InterfaceEditorWindow
        {
            DataContext = viewModel
        };
        await window.ShowDialog(owner);
        return window.Result;
    }

    /// <summary>
    /// Shows the tunnel Async.
    /// </summary>
    /// <param name="viewModel">The view Model.</param>
    /// <returns>The resulting task&lt; Tunnel Desired&gt;, or `null` when unavailable.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public async Task<TunnelDesired?> ShowTunnelAsync(TunnelEditorViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        var owner = GetOwner();
        if (owner is null)
        {
            return null;
        }

        var window = new TunnelEditorWindow
        {
            DataContext = viewModel
        };
        await window.ShowDialog(owner);
        return window.Result;
    }

    /// <inheritdoc />
    public async Task ShowWireGuardKeysAsync(WireGuardKeysViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        var owner = GetOwner();
        if (owner is not null)
        {
            var window = new WireGuardKeysWindow { DataContext = viewModel };
            await window.ShowDialog(owner);
        }
    }

    /// <inheritdoc />
    public async Task ShowDetailsAsync(NetworkResourceDetailsViewModel details)
    {
        ArgumentNullException.ThrowIfNull(details);
        var owner = GetOwner();
        if (owner is not null)
        {
            var window = new NetworkResourceDetailsWindow
            {
                DataContext = details
            };
            await window.ShowDialog(owner);
        }
    }

    /// <summary>
    /// Gets the owner.
    /// </summary>
    /// <returns>The resulting window, or `null` when unavailable.</returns>
    private static Window? GetOwner()
    {
        return (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
    }
}
