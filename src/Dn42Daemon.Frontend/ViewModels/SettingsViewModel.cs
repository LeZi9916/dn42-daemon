using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using System;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Represents a selectable theme option.
    /// </summary>
    public sealed class ThemeOption
    {
        /// <summary>
        /// Initializes a new instance of the ThemeOption class.
        /// </summary>
        /// <param name="key">The key.</param>
        /// <param name="label">The label.</param>
        public ThemeOption(string key, string label)
        {
            Key = key;
            Label = label;
        }

        /// <summary>
        /// Gets or sets the key.
        /// </summary>
        public string Key { get; }

        /// <summary>
        /// Gets the display label for this option.
        /// </summary>
        public string Label { get; }
    }

    /// <summary>
    /// View model that manages settings state and user interactions.
    /// </summary>
    public sealed partial class SettingsViewModel : ObservableObject
    {
        /// <summary>
        /// Backing field that stores the settings.
        /// </summary>
        private readonly AppSettings _settings;
        /// <summary>
        /// Backing field that stores the dialogs.
        /// </summary>
        private readonly IDialogService _dialogs;
        /// <summary>
        /// Backing field that stores the default Project Root.
        /// </summary>
        private readonly string _defaultProjectRoot = AppSettings.GetDefaultProjectRoot();
        /// <summary>
        /// Backing field that stores the settings File Path.
        /// </summary>
        private readonly string _settingsFilePath = AppSettings.SettingsPath;
        /// <summary>
        /// Backing field that stores the theme Options.
        /// </summary>
        private readonly IReadOnlyList<ThemeOption> _themeOptions =
        [
            new(AppSettings.ThemeSystem, "跟随系统"),
            new(AppSettings.ThemeLight, "浅色"),
            new(AppSettings.ThemeDark, "深色")
        ];
        /// <summary>
        /// Backing field that stores the auth Methods.
        /// </summary>
        private readonly IReadOnlyList<AuthMethodOption> _authMethods = AuthMethodOption.All;
        /// <summary>
        /// Backing field that stores the syncing Theme.
        /// </summary>
        private bool _syncingTheme;
        /// <summary>
        /// Backing field that stores the syncing Default Auth.
        /// </summary>
        private bool _syncingDefaultAuth;

        /// <summary>
        /// Backing field for the project Root observable property.
        /// </summary>
        [ObservableProperty]
        private string _projectRoot = string.Empty;

        /// <summary>
        /// Backing field for the refs Root observable property.
        /// </summary>
        [ObservableProperty]
        private string _refsRoot = string.Empty;

        /// <summary>
        /// Backing field for the bird Root observable property.
        /// </summary>
        [ObservableProperty]
        private string _birdRoot = string.Empty;

        /// <summary>
        /// Backing field for the auto Load observable property.
        /// </summary>
        [ObservableProperty]
        private bool _autoLoad = true;

        /// <summary>
        /// Backing field for the selected Theme observable property.
        /// </summary>
        [ObservableProperty]
        private ThemeOption? _selectedTheme;

        /// <summary>
        /// Backing field for the selected Default Auth Method observable property.
        /// </summary>
        [ObservableProperty]
        private AuthMethodOption? _selectedDefaultAuthMethod;

        /// <summary>
        /// Backing field for the default Pgp Secret Key Path observable property.
        /// </summary>
        [ObservableProperty]
        private string _defaultPgpSecretKeyPath = string.Empty;

        /// <summary>
        /// Backing field for the default Ssh Private Key Path observable property.
        /// </summary>
        [ObservableProperty]
        private string _defaultSshPrivateKeyPath = string.Empty;

        /// <summary>
        /// Backing field for the default Ssh Principal observable property.
        /// </summary>
        [ObservableProperty]
        private string _defaultSshPrincipal = string.Empty;

        /// <summary>
        /// Backing field for the status Message observable property.
        /// </summary>
        [ObservableProperty]
        private string _statusMessage = "设置只保存在本机。";

        /// <summary>
        /// Initializes a new instance of the SettingsViewModel class.
        /// </summary>
        /// <param name="settings">The settings.</param>
        /// <param name="dialogs">The dialogs.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public SettingsViewModel(AppSettings settings, IDialogService dialogs)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentNullException.ThrowIfNull(dialogs);

            _settings = settings;
            _dialogs = dialogs;
            SyncFromSettings();
        }

        /// <summary>
        /// Gets or sets the default Project Root.
        /// </summary>
        public string DefaultProjectRoot => _defaultProjectRoot;

        /// <summary>
        /// Gets or sets the settings File Path.
        /// </summary>
        public string SettingsFilePath => _settingsFilePath;

        /// <summary>
        /// Gets or sets the theme Options.
        /// </summary>
        public IReadOnlyList<ThemeOption> ThemeOptions => _themeOptions;

        /// <summary>
        /// Gets or sets the auth Methods.
        /// </summary>
        public IReadOnlyList<AuthMethodOption> AuthMethods => _authMethods;

        /// <summary>
        /// Performs sync From Settings.
        /// </summary>
        public void SyncFromSettings()
        {
            ProjectRoot = _settings.ProjectRoot;
            RefsRoot = _settings.RefsRoot;
            BirdRoot = _settings.BirdRoot;
            AutoLoad = _settings.AutoLoad;
            SyncTheme();
            SyncDefaultAuthentication();
            DefaultPgpSecretKeyPath = _settings.DefaultPgpSecretKeyPath;
            DefaultSshPrivateKeyPath = _settings.DefaultSshPrivateKeyPath;
            DefaultSshPrincipal = _settings.DefaultSshPrincipal;
        }

        /// <summary>
        /// Performs sync Theme.
        /// </summary>
        public void SyncTheme()
        {
            _syncingTheme = true;
            SelectedTheme = _themeOptions.FirstOrDefault(
                option => string.Equals(option.Key, _settings.Theme, StringComparison.Ordinal)) ?? _themeOptions[0];
            _syncingTheme = false;
        }

        /// <summary>
        /// Performs sync Default Authentication.
        /// </summary>
        public void SyncDefaultAuthentication()
        {
            _syncingDefaultAuth = true;
            SelectedDefaultAuthMethod = AuthMethodOption.Find(_settings.DefaultAuthenticationMethod);
            _syncingDefaultAuth = false;
        }

        /// <summary>
        /// Handles the selected Theme Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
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

        /// <summary>
        /// Handles the selected Default Auth Method Changed event or notification.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        partial void OnSelectedDefaultAuthMethodChanged(AuthMethodOption? value)
        {
            if (_syncingDefaultAuth || value is null)
            {
                return;
            }

            StatusMessage = "默认认证方式已更改，点击“保存设置”生效。";
        }

        /// <summary>
        /// Saves the settings.
        /// </summary>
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
                _settings.DefaultAuthenticationMethod =
                    SelectedDefaultAuthMethod?.Method ?? AuthenticationMethod.OpenPgp;
                _settings.DefaultPgpSecretKeyPath = DefaultPgpSecretKeyPath.Trim();
                _settings.DefaultSshPrivateKeyPath = DefaultSshPrivateKeyPath.Trim();
                _settings.DefaultSshPrincipal = DefaultSshPrincipal.Trim();
                _settings.Normalize();
                _settings.Save();
                ProjectRoot = _settings.ProjectRoot;
                BirdRoot = _settings.BirdRoot;
                DefaultPgpSecretKeyPath = _settings.DefaultPgpSecretKeyPath;
                DefaultSshPrivateKeyPath = _settings.DefaultSshPrivateKeyPath;
                DefaultSshPrincipal = _settings.DefaultSshPrincipal;
                StatusMessage = "设置已保存：" + AppSettings.SettingsPath;
            }
            catch (Exception ex)
            {
                StatusMessage = "保存设置失败：" + ex.Message;
            }
        }

        /// <summary>
        /// Performs browse Project Root.
        /// </summary>
        /// <returns>The task.</returns>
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

        /// <summary>
        /// Performs browse Refs Root.
        /// </summary>
        /// <returns>The task.</returns>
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

        /// <summary>
        /// Performs browse Default Pgp Secret Key Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand]
        private async Task BrowseDefaultPgpSecretKeyAsync()
        {
            var path = await PickFileAsync("选择默认客户端 PGP 私钥文件", DefaultPgpSecretKeyPath);
            if (path is not null)
            {
                DefaultPgpSecretKeyPath = path;
                StatusMessage = "已选择默认 PGP 私钥文件；口令只在连接时临时使用，不会保存。";
            }
        }

        /// <summary>
        /// Performs browse Default Ssh Private Key Async.
        /// </summary>
        /// <returns>The task.</returns>
        [RelayCommand]
        private async Task BrowseDefaultSshPrivateKeyAsync()
        {
            var path = await PickFileAsync("选择默认客户端 SSH 私钥文件", DefaultSshPrivateKeyPath);
            if (path is not null)
            {
                DefaultSshPrivateKeyPath = path;
                StatusMessage = "已选择默认 SSH 私钥文件，点击“保存设置”生效。";
            }
        }

        /// <summary>
        /// Performs use Default Project Root.
        /// </summary>
        [RelayCommand]
        private void UseDefaultProjectRoot()
        {
            ProjectRoot = DefaultProjectRoot;
            StatusMessage = "已恢复默认项目目录，点击“保存设置”生效。";
        }

        /// <summary>
        /// Performs reload Settings.
        /// </summary>
        [RelayCommand]
        private void ReloadSettings()
        {
            SyncFromSettings();
            ThemeManager.Apply(_settings.Theme);
            StatusMessage = "已重新读取当前设置。";
        }

        /// <summary>
        /// Performs pick Folder Async.
        /// </summary>
        /// <param name="title">The title.</param>
        /// <param name="initialPath">The initial Path.</param>
        /// <returns>The resulting task&lt;string&gt;, or `null` when unavailable.</returns>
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

        /// <summary>
        /// Performs pick File Async.
        /// </summary>
        /// <param name="title">The title.</param>
        /// <param name="initialPath">The initial Path.</param>
        /// <returns>The resulting task&lt;string&gt;, or `null` when unavailable.</returns>
        private async Task<string?> PickFileAsync(string title, string initialPath)
        {
            try
            {
                return await _dialogs.PickFileAsync(title, initialPath);
            }
            catch (Exception ex)
            {
                StatusMessage = "打开文件选择器失败：" + ex.Message;
                return null;
            }
        }
    }
}
