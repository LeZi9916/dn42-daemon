using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Dn42Daemon.Frontend.Services
{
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
        public async Task<string?> PickFileAsync(string title, string? initialPath)
        {
            var owner = GetOwner();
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
                Content = "确定",
                HorizontalAlignment = HorizontalAlignment.Right,
                MinWidth = 88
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
                        closeButton
                    }
                }
            };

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
            var owner = GetOwner();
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
}
