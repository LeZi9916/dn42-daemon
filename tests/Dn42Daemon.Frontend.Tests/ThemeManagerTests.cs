using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class ThemeManagerTests
    {
        [Theory]
        [InlineData(AppSettings.ThemeLight, false)]
        [InlineData(AppSettings.ThemeDark, true)]
        public void ExplicitThemePreferencesResolveWithoutAnApplication(string theme, bool isDark)
        {
            Assert.Equal(isDark, ThemeManager.IsDark(theme));
        }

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
