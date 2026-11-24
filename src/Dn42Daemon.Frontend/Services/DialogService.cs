using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Dn42Daemon.Frontend.Services
{
    public sealed class DialogService : IDialogService
    {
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

        private static Window? GetOwner()
        {
            return (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        }
    }
}
