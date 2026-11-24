using Dn42Daemon.Contracts.Protocol;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Frontend.Services
{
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
