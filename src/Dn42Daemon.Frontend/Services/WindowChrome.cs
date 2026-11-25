using Avalonia.Controls;
using Avalonia.Styling;
using System.Runtime.InteropServices;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Blends the native Windows title bar with the application theme. Other platforms
    /// keep their native window chrome.
    /// </summary>
    internal static class WindowChrome
    {
        /// <summary>
        /// Defines the immersive Dark Mode constant.
        /// </summary>
        private const int ImmersiveDarkMode = 20;
        /// <summary>
        /// Defines the legacy Immersive Dark Mode constant.
        /// </summary>
        private const int LegacyImmersiveDarkMode = 19;
        /// <summary>
        /// Defines the border Color constant.
        /// </summary>
        private const int BorderColor = 34;
        /// <summary>
        /// Defines the caption Color constant.
        /// </summary>
        private const int CaptionColor = 35;
        /// <summary>
        /// Defines the text Color constant.
        /// </summary>
        private const int TextColor = 36;

        /// <summary>
        /// Applies the theme.
        /// </summary>
        /// <param name="window">The window.</param>
        public static void ApplyTheme(Window window)
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            var handle = window.TryGetPlatformHandle()?.Handle;
            if (handle is null || handle == IntPtr.Zero)
            {
                return;
            }

            var isDark = window.ActualThemeVariant == ThemeVariant.Dark;
            var darkMode = isDark ? 1 : 0;
            var applied = DwmSetWindowAttribute(handle.Value, ImmersiveDarkMode, ref darkMode, sizeof(int));
            if (applied != 0)
            {
                _ = DwmSetWindowAttribute(handle.Value, LegacyImmersiveDarkMode, ref darkMode, sizeof(int));
            }

            SetColor(handle.Value, CaptionColor, isDark ? 0x0D1219u : 0xFFFFFFu);
            SetColor(handle.Value, TextColor, isDark ? 0xE8EFFAu : 0x0F1B2Du);
            SetColor(handle.Value, BorderColor, isDark ? 0x223043u : 0xE3E8F1u);
        }

        /// <summary>
        /// Sets the color.
        /// </summary>
        /// <param name="window">The window.</param>
        /// <param name="attribute">The attribute.</param>
        /// <param name="rgb">The rgb.</param>
        private static void SetColor(IntPtr window, int attribute, uint rgb)
        {
            var colorRef = (int)(((rgb & 0x0000FFu) << 16) | (rgb & 0x00FF00u) | ((rgb & 0xFF0000u) >> 16));
            _ = DwmSetWindowAttribute(window, attribute, ref colorRef, sizeof(int));
        }

#pragma warning disable SYSLIB1054 // The source-generated interop shape is unnecessary for one DWM call.
        /// <summary>
        /// Performs dwm Set Window Attribute.
        /// </summary>
        /// <param name="window">The window.</param>
        /// <param name="attribute">The attribute.</param>
        /// <param name="value">The value to assign.</param>
        /// <param name="size">The size.</param>
        /// <returns>The int.</returns>
        [DllImport("dwmapi.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
#pragma warning restore SYSLIB1054
    }
}
