using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Dn42Daemon.Frontend.Services;

/// <summary>
/// Service that provides dialog operations.
/// </summary>
public sealed class DialogService : IDialogService
{
    /// <summary>
    /// Performs pick Folder Async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="initialPath">The optional initial Path.</param>
    /// <returns>The resulting task&lt;string&gt;, or `null` when unavailable.</returns>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    public async Task<string?> PickFolderAsync(string title, string? initialPath)
    {
        var owner = GetOwner();
        if (owner is null || !owner.StorageProvider.CanPickFolder)
        {
            return null;
        }

        IStorageFolder? suggested = null;
        if (!string.IsNullOrWhiteSpace(initialPath) && Directory.Exists(initialPath))
        {
            try
            {
                suggested = await owner.StorageProvider.TryGetFolderFromPathAsync(initialPath);
            }
            catch (ArgumentException)
            {
                suggested = null;
            }
            catch (IOException)
            {
                suggested = null;
            }
            catch (UnauthorizedAccessException)
            {
                suggested = null;
            }
        }

        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = suggested
        });

        var folder = folders.Count > 0 ? folders[0] : null;
        return folder?.TryGetLocalPath();
    }

    /// <summary>
    /// Performs pick File Async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="initialPath">The optional initial Path.</param>
    /// <returns>The resulting task&lt;string&gt;, or `null` when unavailable.</returns>
    /// <exception cref="ArgumentException">Thrown when an argument is invalid.</exception>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    public Task<string?> PickFileAsync(string title, string? initialPath)
    {
        return PickFileAsync(GetOwner(), title, initialPath);
    }

    /// <summary>Opens a local file picker attached to its initiating window.</summary>
    /// <param name="owner">The window that owns the picker.</param>
    /// <param name="title">The title of the picker.</param>
    /// <param name="initialPath">An optional existing file that determines the initial folder.</param>
    /// <returns>The selected local path, or null.</returns>
    internal static async Task<string?> PickFileAsync(Window? owner, string title, string? initialPath)
    {
        if (owner is null || !owner.StorageProvider.CanOpen)
        {
            return null;
        }

        IStorageFile? suggested = null;
        if (!string.IsNullOrWhiteSpace(initialPath) && File.Exists(initialPath))
        {
            try
            {
                suggested = await owner.StorageProvider.TryGetFileFromPathAsync(initialPath);
            }
            catch (ArgumentException)
            {
                suggested = null;
            }
            catch (IOException)
            {
                suggested = null;
            }
            catch (UnauthorizedAccessException)
            {
                suggested = null;
            }
        }

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = suggested is null ? null : await TryGetParentAsync(suggested)
        });

        var file = files.Count > 0 ? files[0] : null;
        return file?.TryGetLocalPath();
    }

    /// <summary>
    /// Attempts to get Parent Async.
    /// </summary>
    /// <param name="file">The file.</param>
    /// <returns>The resulting task&lt; I Storage Folder&gt;, or `null` when unavailable.</returns>
    /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
    private static async Task<IStorageFolder?> TryGetParentAsync(IStorageFile file)
    {
        try
        {
            var folder = await file.GetParentAsync();
            return folder;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Prompts for the passphrase of a local SSH private key.</summary>
    /// <param name="nodeName">The node identified in the prompt.</param>
    /// <param name="cancellationToken">Cancels and closes the prompt.</param>
    /// <returns>The transient response, or null when canceled.</returns>
    public Task<string?> PromptSshPassphraseAsync(string nodeName, CancellationToken cancellationToken)
    {
        return PromptSshPassphraseAsync(GetOwner(), nodeName, cancellationToken);
    }

    /// <summary>Opens the owned private key passphrase dialog.</summary>
    /// <param name="owner">The window behind the prompt.</param>
    /// <param name="nodeName">The node identified in the prompt.</param>
    /// <param name="cancellationToken">Cancels and closes the prompt.</param>
    /// <returns>The transient response, or null when canceled.</returns>
    internal static async Task<string?> PromptSshPassphraseAsync(Window? owner, string nodeName, CancellationToken cancellationToken)
    {
        if (owner is null || cancellationToken.IsCancellationRequested)
        {
            return null;
        }

        var entry = new TextBox { PasswordChar = '●', PlaceholderText = "SSH 私钥口令" };
        AutomationProperties.SetName(entry, "SSH 私钥口令");
        var submit = new Button { Content = "解锁", IsDefault = true, IsEnabled = false };
        submit.Classes.Add("primary");
        var cancel = new Button { Content = "取消", IsCancel = true };
        cancel.Classes.Add("secondary");
        var window = new Window
        {
            Title = "解锁 SSH 私钥",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 14,
                Children =
                {
                    new TextBlock { Text = $"输入节点 {nodeName} 的 SSH 私钥口令。", TextWrapping = TextWrapping.Wrap },
                    entry,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancel, submit }
                    }
                }
            }
        };
        window.Opened += (_, _) =>
        {
            WindowChrome.ApplyTheme(window);
            entry.Focus();
        };
        entry.TextChanged += (_, _) => submit.IsEnabled = !string.IsNullOrEmpty(entry.Text);
        submit.Click += (_, _) =>
        {
            if (submit.IsEnabled)
            {
                window.Close(entry.Text);
            }
        };
        cancel.Click += (_, _) => window.Close();
        window.Closed += (_, _) => entry.Text = string.Empty;

        using var registration = cancellationToken.Register(() => Dispatcher.UIThread.Post(() =>
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }));
        return await window.ShowDialog<string?>(owner);
    }

    /// <summary>
    /// Shows the message Async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <returns>The task.</returns>
    public async Task ShowMessageAsync(string title, string message)
    {
        var owner = GetOwner();
        if (owner is null)
        {
            return;
        }

        var closeButton = new Button
        {
            Content = "关闭",
            HorizontalAlignment = HorizontalAlignment.Right,
            MinWidth = 88,
            IsCancel = true,
            IsDefault = true
        };
        var text = new ScrollViewer
        {
            Content = new SelectableTextBlock
            {
                Text = message,
                TextWrapping = TextWrapping.Wrap
            }
        };
        var layout = new Grid
        {
            Margin = new Thickness(24),
            RowDefinitions = new RowDefinitions("*,16,Auto"),
            Children = { text, closeButton }
        };
        Grid.SetRow(closeButton, 2);
        var window = new Window
        {
            Title = title,
            Width = 620,
            Height = 500,
            MinWidth = 380,
            MinHeight = 260,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = layout
        };

        window.Opened += (_, _) => WindowChrome.ApplyTheme(window);
        closeButton.Click += (_, _) => window.Close();
        await window.ShowDialog(owner);
    }

    /// <summary>
    /// Performs confirm Async.
    /// </summary>
    /// <param name="title">The title.</param>
    /// <param name="message">The message.</param>
    /// <param name="confirmText">The confirm Text.</param>
    /// <param name="cancelText">The cancel Text.</param>
    /// <returns>The task&lt;bool&gt;.</returns>
    public async Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText = "确定",
        string cancelText = "取消")
    {
        var desktop = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        var owner = desktop?.Windows.FirstOrDefault(static window => window.IsActive) ?? desktop?.MainWindow;
        if (owner is null)
        {
            return false;
        }

        var confirmed = false;
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var confirmButton = new Button
        {
            Content = confirmText,
            MinWidth = 88,
            IsDefault = true
        };
        var cancelButton = new Button
        {
            Content = cancelText,
            MinWidth = 88,
            IsCancel = true
        };

        var window = new Window
        {
            Title = title,
            Width = 520,
            Height = 240,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = message,
                        TextWrapping = TextWrapping.Wrap
                    },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children =
                        {
                            cancelButton,
                            confirmButton
                        }
                    }
                }
            }
        };

        confirmButton.Click += (_, _) =>
        {
            confirmed = true;
            window.Close();
        };
        cancelButton.Click += (_, _) => window.Close();
        window.Closed += (_, _) => completion.TrySetResult(confirmed);
        await window.ShowDialog(owner);
        return await completion.Task;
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
