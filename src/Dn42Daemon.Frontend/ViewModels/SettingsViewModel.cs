using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Frontend.Services;
using System;
using System.Threading.Tasks;

namespace Dn42Daemon.Frontend.ViewModels;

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
public sealed partial class SettingsViewModel : WorkspaceViewModel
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
    /// Backing field that stores the syncing Theme.
    /// </summary>
    private bool _syncingTheme;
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
    /// Performs sync From Settings.
    /// </summary>
    public void SyncFromSettings()
    {
        ProjectRoot = _settings.ProjectRoot;
        RefsRoot = _settings.RefsRoot;
        BirdRoot = _settings.BirdRoot;
        AutoLoad = _settings.AutoLoad;
        SyncTheme();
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
        Notify("设置", StatusMessage, NotificationSeverity.Information);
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
            _settings.Normalize();
            _settings.Save();
            ProjectRoot = _settings.ProjectRoot;
            BirdRoot = _settings.BirdRoot;
            StatusMessage = "设置已保存：" + AppSettings.SettingsPath;
            Notify("设置", "已保存本机设置。");
        }
        catch (Exception ex)
        {
            StatusMessage = "保存设置失败：" + ex.Message;
            Notify("设置", StatusMessage, NotificationSeverity.Error);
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
            Notify("设置", StatusMessage);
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
            Notify("设置", StatusMessage);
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
        Notify("设置", StatusMessage);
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
        Notify("设置", StatusMessage);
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
            Notify("设置", StatusMessage, NotificationSeverity.Error);
            return null;
        }
    }

}
