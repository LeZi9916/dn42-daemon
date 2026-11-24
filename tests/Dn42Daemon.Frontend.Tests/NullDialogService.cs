using Dn42Daemon.Frontend.Services;

namespace Dn42Daemon.Frontend.Tests
{
    internal sealed class NullDialogService : IDialogService
    {
        public bool ConfirmResult { get; set; }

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

        public Task<bool> ConfirmAsync(
            string title,
            string message,
            string confirmText = "确定",
            string cancelText = "取消")
        {
            return Task.FromResult(ConfirmResult);
        }
    }
}
