using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Frontend.Services;
using System;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed class ThemeOption
    {
        public ThemeOption(string key, string label)
        {
            Key = key;
            Label = label;
        }

        public string Key { get; }

        public string Label { get; }
    }

    public sealed partial class SettingsViewModel : ObservableObject
    {
        private readonly AppSettings _settings;
        private readonly IDialogService _dialogs;
        private readonly string _defaultProjectRoot = AppSettings.GetDefaultProjectRoot();
        private readonly string _settingsFilePath = AppSettings.SettingsPath;
        private readonly IReadOnlyList<ThemeOption> _themeOptions =
        [
            new(AppSettings.ThemeSystem, "跟随系统"),
            new(AppSettings.ThemeLight, "浅色"),
            new(AppSettings.ThemeDark, "深色")
        ];
        private bool _syncingTheme;

        [ObservableProperty]
        private string _projectRoot = string.Empty;

        [ObservableProperty]
        private string _refsRoot = string.Empty;

        [ObservableProperty]
        private string _birdRoot = string.Empty;

        [ObservableProperty]
        private bool _autoLoad = true;

        [ObservableProperty]
        private ThemeOption? _selectedTheme;

        [ObservableProperty]
        private string _statusMessage = "设置只保存在本机。";

        public SettingsViewModel(AppSettings settings, IDialogService dialogs)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(dialogs);

            _settings = settings;
            _dialogs = dialogs;
            SyncFromSettings();
        }

        public string DefaultProjectRoot => _defaultProjectRoot;

        public string SettingsFilePath => _settingsFilePath;

        public IReadOnlyList<ThemeOption> ThemeOptions => _themeOptions;

        public void SyncFromSettings()
        {
            ProjectRoot = _settings.ProjectRoot;
            RefsRoot = _settings.RefsRoot;
            BirdRoot = _settings.BirdRoot;
            AutoLoad = _settings.AutoLoad;
            SyncTheme();
        }

        public void SyncTheme()
        {
            _syncingTheme = true;
            SelectedTheme = _themeOptions.FirstOrDefault(
                option => string.Equals(option.Key, _settings.Theme, StringComparison.Ordinal)) ?? _themeOptions[0];
            _syncingTheme = false;
        }

        partial void OnSelectedThemeChanged(ThemeOption? value)
        {
            if (_syncingTheme || value is null)
            {
                return;
            }

            _settings.Theme = value.Key;
            ThemeManager.Apply(value.Key);
            StatusMessage = "外观已切换，点击“保存设置”可保留该偏好。";
        }

        [RelayCommand]
        private void SaveSettings()
        {
            try
            {
                _settings.ProjectRoot = string.IsNullOrWhiteSpace(ProjectRoot)
                    ? AppSettings.GetDefaultProjectRoot()
                    : ProjectRoot.Trim();
                _settings.RefsRoot = RefsRoot.Trim();
                _settings.BirdRoot = string.IsNullOrWhiteSpace(BirdRoot)
                    ? AppSettings.DefaultBirdRoot
                    : BirdRoot.Trim();
                _settings.AutoLoad = AutoLoad;
                _settings.Save();
                ProjectRoot = _settings.ProjectRoot;
                BirdRoot = _settings.BirdRoot;
                StatusMessage = "设置已保存：" + AppSettings.SettingsPath;
            }
            catch (Exception ex)
            {
                StatusMessage = "保存设置失败：" + ex.Message;
            }
        }

        [RelayCommand]
        private async Task BrowseProjectRoot()
        {
            var folder = await PickFolderAsync("选择项目目录", ProjectRoot);
            if (folder is not null)
            {
                ProjectRoot = folder;
                StatusMessage = "已选择项目目录，点击“保存设置”生效。";
            }
        }

        [RelayCommand]
        private async Task BrowseRefsRoot()
        {
            var folder = await PickFolderAsync("选择 refs 目录", RefsRoot);
            if (folder is not null)
            {
                RefsRoot = folder;
                StatusMessage = "已选择 refs 目录，点击“保存设置”生效。";
            }
        }

        [RelayCommand]
        private void UseDefaultProjectRoot()
        {
            ProjectRoot = DefaultProjectRoot;
            StatusMessage = "已恢复默认项目目录，点击“保存设置”生效。";
        }

        [RelayCommand]
        private void ReloadSettings()
        {
            SyncFromSettings();
            ThemeManager.Apply(_settings.Theme);
            StatusMessage = "已重新读取当前设置。";
        }

        private async Task<string?> PickFolderAsync(string title, string initialPath)
        {
            try
            {
                return await _dialogs.PickFolderAsync(title, initialPath);
            }
            catch (Exception ex)
            {
                StatusMessage = "打开目录选择器失败：" + ex.Message;
                return null;
            }
        }
    }
}
