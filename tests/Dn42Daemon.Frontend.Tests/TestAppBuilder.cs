using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Dn42Daemon.Frontend.Tests.TestAppBuilder))]

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Provides the test app builder implementation used by tests.
    /// </summary>
    public static class TestAppBuilder
    {
        /// <summary>
        /// Builds avalonia app.
        /// </summary>
        /// <returns>The computed result.</returns>
        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions
                {
                    UseHeadlessDrawing = true
                });
        }
    }
}
