namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Defines the contract for dialog Service operations.
/// </summary>
public interface IDialogService
{
    /// <summary>
    /// Performs pick Folder Async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="initialPath">The optional initial Path.</param>
    /// <returns>The resulting task&lt;string&gt;, or `null` when unavailable.</returns>
    Task<string?> PickFolderAsync(string title, string? initialPath);

    /// <summary>
    /// Performs pick File Async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="initialPath">The optional initial Path.</param>
    /// <returns>The resulting task&lt;string&gt;, or `null` when unavailable.</returns>
    Task<string?> PickFileAsync(string title, string? initialPath);

    /// <summary>Prompts for the passphrase of a local SSH key for the specified node.</summary>
    /// <param name="nodeName">The node whose connection requires unlocking a key.</param>
    /// <param name="cancellationToken">Cancels and closes the prompt.</param>
    /// <returns>The transient response, or null when dismissed.</returns>
    Task<string?> PromptSshPassphraseAsync(string nodeName, CancellationToken cancellationToken);

    /// <summary>
    /// Shows the message Async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
    Task ShowMessageAsync(string title, string message);

    /// <summary>
    /// Performs confirm Async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <param name="confirmText">The confirm Text.</param>
    /// <param name="cancelText">The cancel Text.</param>
    /// <returns>The task&lt;bool&gt;.</returns>
    Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText = "确定",
        string cancelText = "取消");
}
