namespace Dn42Daemon.Frontend.Services
{
    public interface IDialogService
    {
        Task<string?> PickFolderAsync(string title, string? initialPath);

        Task<string?> PickFileAsync(string title, string? initialPath);

        Task ShowMessageAsync(string title, string message);

        Task<bool> ConfirmAsync(
            string title,
            string message,
            string confirmText = "确定",
            string cancelText = "取消");
    }
}
