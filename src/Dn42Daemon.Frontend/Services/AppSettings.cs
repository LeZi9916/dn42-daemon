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
        public const string CustomIdPrefix = "custom:";

        public const int MaxCustomColumns = 8;

        public const int MaxHeaderLength = 24;

        public const int MaxTemplateLength = 200;

        public const double MinWidth = 60;

        public const double MaxWidth = 400;

        public const double DefaultCustomWidth = 160;

        /// <summary>Width of the always visible node name column.</summary>
        public const double DefaultNameColumnWidth = 220;

        public const double MinNameColumnWidth = 140;

        public const double MaxNameColumnWidth = 480;

        public string Id { get; set; } = string.Empty;

        public string Header { get; set; } = string.Empty;

        public double Width { get; set; }

        public bool IsVisible { get; set; } = true;

        public string Template { get; set; } = string.Empty;

        public bool IsCustom => Id.StartsWith(CustomIdPrefix, StringComparison.Ordinal);
    }

    public sealed class AppSettings
    {
        public const string DefaultBirdRoot = "/etc/bird";

        public const string ThemeSystem = "System";
        public const string ThemeLight = "Light";
        public const string ThemeDark = "Dark";

        private const string AppDirectoryName = "Dn42Daemon";
        private const string SettingsFileName = "settings.json";
        private const string DefaultProjectName = "dn42";

        private static readonly JsonSerializerOptions s_jsonOptions = new()
        {
            WriteIndented = true
        };

        public string ProjectRoot { get; set; } = GetDefaultProjectRoot();

        public string RefsRoot { get; set; } = FindDefaultRefsRoot();

        public string BirdRoot { get; set; } = DefaultBirdRoot;

        public bool AutoLoad { get; set; } = true;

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

        public static string SettingsPath => Path.Combine(GetAppDataDirectory(), SettingsFileName);

        public static string GetDefaultProjectRoot()
        {
            return Path.Combine(GetAppDataDirectory(), "projects", DefaultProjectName);
        }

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

        public void Save()
        {
            var directory = Path.GetDirectoryName(SettingsPath) ?? GetAppDataDirectory();
            Directory.CreateDirectory(directory);
            var json = JsonSerializer.Serialize(this, s_jsonOptions);
            var temporaryPath = SettingsPath + ".tmp";
            File.WriteAllText(temporaryPath, json, new UTF8Encoding(false));
            File.Move(temporaryPath, SettingsPath, overwrite: true);
        }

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

        private static string NormalizeOptionalText(string? value)
        {
            return value?.Trim() ?? string.Empty;
        }

        private static string GetAppDataDirectory()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                AppDirectoryName);
        }
    }
}
