using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for theme manager.
    /// </summary>
    public sealed class ThemeManagerTests
    {
        /// <summary>
        /// Explicit theme preferences resolve without an application.
        /// </summary>
        /// <param name="theme">The theme.</param>
        /// <param name="isDark">The is dark.</param>
        [Theory]
        [InlineData(AppSettings.ThemeLight, false)]
        [InlineData(AppSettings.ThemeDark, true)]
        public void ExplicitThemePreferencesResolveWithoutAnApplication(string theme, bool isDark)
        {
            Assert.Equal(isDark, ThemeManager.IsDark(theme));
        }

        /// <summary>
        /// Unknown theme preference falls back to system.
        /// </summary>
        [Fact]
        public void UnknownThemePreferenceFallsBackToSystem()
        {
            var settings = new AppSettings
            {
                Theme = "unknown"
            };

            settings.Normalize();

            Assert.Equal(AppSettings.ThemeSystem, settings.Theme);
        }
    }
}
