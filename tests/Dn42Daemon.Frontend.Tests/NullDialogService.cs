using Dn42Daemon.Frontend.Services;

namespace Dn42Daemon.Frontend.Tests
{
    internal sealed class NullDialogService : IDialogService
    {
        public Task<string?> PickFolderAsync(string title, string? initialPath)
        {
            return Task.FromResult<string?>(null);
        }

        public Task<string?> PickFileAsync(string title, string? initialPath)
        {
            return Task.FromResult<string?>(null);
        }

        public Task ShowMessageAsync(string title, string message)
        {
            return Task.CompletedTask;
        }
    }
}
