using Avalonia;
using Avalonia.Styling;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Applies the persisted appearance preference to the Avalonia application.
    /// </summary>
    public static class ThemeManager
    {
        /// <summary>
        /// Raised when theme Changed occurs.
        /// </summary>
        public static event EventHandler? ThemeChanged;

        /// <summary>
        /// Performs resolve.
        /// </summary>
        /// <param name="theme">The theme.</param>
        /// <returns>The theme Variant.</returns>
        public static ThemeVariant Resolve(string theme)
        {
            return theme switch
            {
                AppSettings.ThemeLight => ThemeVariant.Light,
                AppSettings.ThemeDark => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
        }

        /// <summary>
        /// Determines whether dark.
        /// </summary>
        /// <param name="theme">The theme.</param>
        /// <returns>`true` if the condition is met; otherwise, `false`.</returns>
        public static bool IsDark(string theme)
        {
            var variant = Resolve(theme);
            return variant == ThemeVariant.Dark ||
                (variant == ThemeVariant.Default && Application.Current?.ActualThemeVariant == ThemeVariant.Dark);
        }

        /// <summary>
        /// Applies the the value.
        /// </summary>
        /// <param name="theme">The theme.</param>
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
