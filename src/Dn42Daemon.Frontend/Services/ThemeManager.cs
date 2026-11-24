using Avalonia;
using Avalonia.Styling;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Applies the persisted appearance preference to the Avalonia application.
    /// </summary>
    public static class ThemeManager
    {
        public static event EventHandler? ThemeChanged;

        public static ThemeVariant Resolve(string theme)
        {
            return theme switch
            {
                AppSettings.ThemeLight => ThemeVariant.Light,
                AppSettings.ThemeDark => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
        }

        public static bool IsDark(string theme)
        {
            var variant = Resolve(theme);
            return variant == ThemeVariant.Dark ||
                (variant == ThemeVariant.Default && Application.Current?.ActualThemeVariant == ThemeVariant.Dark);
        }

        public static void Apply(string theme)
        {
            if (Application.Current is { } application)
            {
                application.RequestedThemeVariant = Resolve(theme);
            }

            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }
    }
}
