using Dn42Daemon.Contracts.Protocol;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// One persisted column of the fleet node list. Built-in columns store their id, header and
    /// visibility; custom columns additionally store a header and a template that may reference
    /// node variables (<c>{{NAME}}</c>).
    /// </summary>
    public sealed class NodeListColumnSetting
    {
        /// <summary>
        /// Defines the custom Id Prefix constant.
        /// </summary>
        public const string CustomIdPrefix = "custom:";

        /// <summary>
        /// Defines the max Custom Columns constant.
        /// </summary>
        public const int MaxCustomColumns = 8;

        /// <summary>
        /// Defines the max Header Length constant.
        /// </summary>
        public const int MaxHeaderLength = 24;

        /// <summary>
        /// Defines the max Template Length constant.
        /// </summary>
        public const int MaxTemplateLength = 200;

        /// <summary>
        /// Defines the min Width constant.
        /// </summary>
        public const double MinWidth = 60;

        /// <summary>
        /// Defines the max Width constant.
        /// </summary>
        public const double MaxWidth = 400;

        /// <summary>
        /// Defines the default Custom Width constant.
        /// </summary>
        public const double DefaultCustomWidth = 160;

        /// <summary>Width of the always visible node name column.</summary>
        public const double DefaultNameColumnWidth = 220;

        /// <summary>
        /// Defines the min Name Column Width constant.
        /// </summary>
        public const double MinNameColumnWidth = 140;

        /// <summary>
        /// Defines the max Name Column Width constant.
        /// </summary>
        public const double MaxNameColumnWidth = 480;

        /// <summary>
        /// Gets or sets the id.
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the header.
        /// </summary>
        public string Header { get; set; } = string.Empty;

        /// <summary>
        /// Gets or sets the width.
        /// </summary>
        public double Width { get; set; }

        /// <summary>
        /// Gets a value indicating whether visible is active.
        /// </summary>
        public bool IsVisible { get; set; } = true;

        /// <summary>
        /// Gets or sets the template.
        /// </summary>
        public string Template { get; set; } = string.Empty;

        /// <summary>
        /// Gets a value indicating whether custom is active.
        /// </summary>
        public bool IsCustom => Id.StartsWith(CustomIdPrefix, StringComparison.Ordinal);
    }

    /// <summary>
    /// Represents app Settings.
    /// </summary>
    public sealed class AppSettings
    {
        /// <summary>
        /// Defines the default Bird Root constant.
        /// </summary>
        public const string DefaultBirdRoot = "/etc/bird";

        /// <summary>
        /// Defines the theme System constant.
        /// </summary>
        public const string ThemeSystem = "System";
        /// <summary>
        /// Defines the theme Light constant.
        /// </summary>
        public const string ThemeLight = "Light";
        /// <summary>
        /// Defines the theme Dark constant.
        /// </summary>
        public const string ThemeDark = "Dark";

        /// <summary>
        /// Defines the app Directory Name constant.
        /// </summary>
        private const string AppDirectoryName = "Dn42Daemon";
        /// <summary>
        /// Defines the settings File Name constant.
        /// </summary>
        private const string SettingsFileName = "settings.json";
        /// <summary>
        /// Defines the default Project Name constant.
        /// </summary>
        private const string DefaultProjectName = "dn42";

        /// <summary>
        /// Shared static state for json Options.
        /// </summary>
        private static readonly JsonSerializerOptions s_jsonOptions = new()
        {
            WriteIndented = true
        };

        /// <summary>
        /// Gets or sets the project Root.
        /// </summary>
        public string ProjectRoot { get; set; } = GetDefaultProjectRoot();

        /// <summary>
        /// Gets or sets the refs Root.
        /// </summary>
        public string RefsRoot { get; set; } = FindDefaultRefsRoot();

        /// <summary>
        /// Gets or sets the bird Root.
        /// </summary>
        public string BirdRoot { get; set; } = DefaultBirdRoot;

        /// <summary>
        /// Gets or sets a value indicating whether auto Load.
        /// </summary>
        public bool AutoLoad { get; set; } = true;

        /// <summary>
        /// Gets or sets the theme.
        /// </summary>
        public string Theme { get; set; } = ThemeSystem;

        /// <summary>
        /// Fallback authentication method used when a node configuration does not define its own
        /// connection settings and no legacy connection profile exists.
        /// </summary>
        public AuthenticationMethod DefaultAuthenticationMethod { get; set; } = AuthenticationMethod.OpenPgp;

        /// <summary>
        /// Fallback client PGP secret key file path. The file is only read on demand; its contents
        /// are never persisted here.
        /// </summary>
        public string DefaultPgpSecretKeyPath { get; set; } = string.Empty;

        /// <summary>
        /// Fallback client SSH private key file path. Node connection settings and legacy profiles
        /// take precedence when they define a path.
        /// </summary>
        public string DefaultSshPrivateKeyPath { get; set; } = string.Empty;

        /// <summary>
        /// Fallback SSH principal used by SSH client identities.
        /// </summary>
        public string DefaultSshPrincipal { get; set; } = string.Empty;

        /// <summary>
        /// Persisted width of the node name column in the fleet list. The list is horizontally
        /// scrollable, so this is what keeps names readable on narrow windows.
        /// </summary>
        public double NodeListNameColumnWidth { get; set; } = NodeListColumnSetting.DefaultNameColumnWidth;

        /// <summary>
        /// Fleet node list layout: built-in column visibility plus user defined columns whose
        /// template may reference node variables. An empty list means "use the built-in defaults".
        /// </summary>
        public List<NodeListColumnSetting> NodeListColumns { get; set; } = [];

        /// <summary>
        /// Gets or sets the settings Path.
        /// </summary>
        public static string SettingsPath => Path.Combine(GetAppDataDirectory(), SettingsFileName);

        /// <summary>
        /// Gets the default Project Root.
        /// </summary>
        /// <returns>The resulting string.</returns>
        public static string GetDefaultProjectRoot()
        {
            return Path.Combine(GetAppDataDirectory(), "projects", DefaultProjectName);
        }

        /// <summary>
        /// Finds the default Refs Root.
        /// </summary>
        /// <returns>The resulting string.</returns>
        public static string FindDefaultRefsRoot()
        {
            var starts = new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() };
            foreach (var start in starts)
            {
                for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                {
                    var candidate = Path.Combine(directory.FullName, "refs");
                    if (File.Exists(Path.Combine(candidate, "bird.conf")))
                    {
                        return candidate;
                    }
                }
            }

            return string.Empty;
        }

        /// <summary>
        /// Loads the the value.
        /// </summary>
        /// <returns>The app Settings.</returns>
        /// <exception cref="IOException">Thrown when an I/O error occurs.</exception>
        /// <exception cref="JsonException">Thrown when JSON parsing or serialization fails.</exception>
        /// <exception cref="UnauthorizedAccessException">Thrown when access is denied.</exception>
        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json);
                    if (settings is not null)
                    {
                        settings.Normalize();
                        return settings;
                    }
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
            catch (JsonException)
            {
            }

            return new AppSettings();
        }

        /// <summary>
        /// Saves the the value.
        /// </summary>
        public void Save()
        {
            var directory = Path.GetDirectoryName(SettingsPath) ?? GetAppDataDirectory();
            Directory.CreateDirectory(directory);
            var json = JsonSerializer.Serialize(this, s_jsonOptions);
            var temporaryPath = SettingsPath + ".tmp";
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }

        /// <summary>
        /// Performs normalize.
        /// </summary>
        public void Normalize()
        {
            if (string.IsNullOrWhiteSpace(ProjectRoot))
            {
                ProjectRoot = GetDefaultProjectRoot();
            }

            if (BirdRoot is null || string.IsNullOrWhiteSpace(BirdRoot))
            {
                BirdRoot = DefaultBirdRoot;
            }

            RefsRoot ??= string.Empty;

            if (Theme is not (ThemeSystem or ThemeLight or ThemeDark))
            {
                Theme = ThemeSystem;
            }

            if (!Enum.IsDefined(DefaultAuthenticationMethod))
            {
                DefaultAuthenticationMethod = AuthenticationMethod.OpenPgp;
            }

            DefaultPgpSecretKeyPath = NormalizeOptionalText(DefaultPgpSecretKeyPath);
            DefaultSshPrivateKeyPath = NormalizeOptionalText(DefaultSshPrivateKeyPath);
            DefaultSshPrincipal = NormalizeOptionalText(DefaultSshPrincipal);
            NodeListColumns = NormalizeColumns(NodeListColumns);
            NodeListNameColumnWidth = NormalizeNameColumnWidth(NodeListNameColumnWidth);
        }

        /// <summary>
        /// Performs normalize Name Column Width.
        /// </summary>
        /// <param name="width">The width.</param>
        /// <returns>The double.</returns>
        public static double NormalizeNameColumnWidth(double width)
        {
            if (double.IsNaN(width) || double.IsInfinity(width) || width <= 0)
            {
                return NodeListColumnSetting.DefaultNameColumnWidth;
            }

            return Math.Clamp(
                width,
                NodeListColumnSetting.MinNameColumnWidth,
                NodeListColumnSetting.MaxNameColumnWidth);
        }

        /// <summary>
        /// Drops malformed node list columns (blank or duplicate ids, more custom columns than the
        /// UI allows) and clamps widths, headers and templates to what the fleet list can render.
        /// </summary>
        private static List<NodeListColumnSetting> NormalizeColumns(
            IEnumerable<NodeListColumnSetting>? columns)
        {
            var result = new List<NodeListColumnSetting>();
            if (columns is null)
            {
                return result;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var customCount = 0;
            foreach (var column in columns)
            {
                if (column is null)
                {
                    continue;
                }

                var id = column.Id?.Trim() ?? string.Empty;
                if (id.Length == 0 || !seen.Add(id))
                {
                    continue;
                }

                var isCustom = id.StartsWith(NodeListColumnSetting.CustomIdPrefix, StringComparison.Ordinal);
                if (isCustom)
                {
                    customCount++;
                    if (customCount > NodeListColumnSetting.MaxCustomColumns)
                    {
                        continue;
                    }
                }

                var header = (column.Header ?? string.Empty).Trim();
                if (header.Length > NodeListColumnSetting.MaxHeaderLength)
                {
                    header = header[..NodeListColumnSetting.MaxHeaderLength];
                }

                if (header.Length == 0)
                {
                    header = isCustom ? "自定义 " + customCount.ToString(System.Globalization.CultureInfo.InvariantCulture) : id;
                }

                var template = (column.Template ?? string.Empty).Trim();
                if (template.Length > NodeListColumnSetting.MaxTemplateLength)
                {
                    template = template[..NodeListColumnSetting.MaxTemplateLength];
                }

                var width = column.Width;
                if (double.IsNaN(width) || double.IsInfinity(width) || width <= 0)
                {
                    width = isCustom ? NodeListColumnSetting.DefaultCustomWidth : 0;
                }
                else
                {
                    width = Math.Clamp(width, NodeListColumnSetting.MinWidth, NodeListColumnSetting.MaxWidth);
                }

                result.Add(new NodeListColumnSetting
                {
                    Id = id,
                    Header = header,
                    Width = width,
                    IsVisible = column.IsVisible,
                    Template = isCustom ? template : string.Empty
                });
            }

            return result;
        }

        /// <summary>
        /// Performs normalize Optional Text.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>The string.</returns>
        private static string NormalizeOptionalText(string? value)
        {
            return value?.Trim() ?? string.Empty;
        }

        /// <summary>
        /// Gets the app Data Directory.
        /// </summary>
        /// <returns>The resulting string.</returns>
        private static string GetAppDataDirectory()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                AppDirectoryName);
        }
    }
}
