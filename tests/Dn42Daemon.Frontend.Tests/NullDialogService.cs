using Dn42Daemon.Frontend.Services;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>
/// Provides the null dialog service implementation used by tests.
/// </summary>
internal sealed class NullDialogService : IDialogService
{
    /// <summary>
    /// Gets or sets the confirm result.
    /// </summary>
    public bool ConfirmResult { get; set; }

    /// <summary>The directory selected by the test.</summary>
    public string? FolderResult { get; set; }

    /// <summary>
    /// Performs pick folder async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="initialPath">The initial path.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task<string?> PickFolderAsync(string title, string? initialPath)
    {
        return Task.FromResult(FolderResult);
    }

    /// <summary>
    /// Performs pick file async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="initialPath">The initial path.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task<string?> PickFileAsync(string title, string? initialPath)
    {
        return Task.FromResult<string?>(null);
    }

    /// <summary>Gets or sets the test response to a private key prompt.</summary>
    public Func<string, CancellationToken, Task<string?>>? PassphrasePrompt { get; set; }

    /// <summary>Gets a simulated passphrase response.</summary>
    /// <param name="nodeName">The target node.</param>
    /// <param name="cancellationToken">The attempt cancellation token.</param>
    /// <returns>The configured response or null.</returns>
    public Task<string?> PromptSshPassphraseAsync(string nodeName, CancellationToken cancellationToken)
    {
        return PassphrasePrompt?.Invoke(nodeName, cancellationToken) ?? Task.FromResult<string?>(null);
    }

    /// <summary>Gets the last title and message presented by the view model.</summary>
    public (string Title, string Message)? LastMessage { get; private set; }

    /// <summary>
    /// Performs show message async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task ShowMessageAsync(string title, string message)
    {
        LastMessage = (title, message);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Performs confirm async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <param name="confirmText">The confirm text.</param>
    /// <param name="cancelText">The cancel text.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText = "确定",
        string cancelText = "取消")
    {
        return Task.FromResult(ConfirmResult);
    }
}
