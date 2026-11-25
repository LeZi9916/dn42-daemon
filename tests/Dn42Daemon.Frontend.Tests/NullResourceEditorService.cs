using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Test double for the modal network editors. Tests set <see cref="InterfaceResult"/> or
    /// <see cref="TunnelResult"/> to simulate the operator accepting the dialog.
    /// </summary>
    internal sealed class NullResourceEditorService : IResourceEditorService
    {
        public InterfaceDesired? InterfaceResult { get; set; }

        public TunnelDesired? TunnelResult { get; set; }

        public int InterfaceShown { get; private set; }

        public int TunnelShown { get; private set; }

        public Task<InterfaceDesired?> ShowInterfaceAsync(InterfaceEditorViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);
            InterfaceShown++;
            return Task.FromResult(InterfaceResult);
        }

        public Task<TunnelDesired?> ShowTunnelAsync(TunnelEditorViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);
            TunnelShown++;
            return Task.FromResult(TunnelResult);
        }
    }
}
