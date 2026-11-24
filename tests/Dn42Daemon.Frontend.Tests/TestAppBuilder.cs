using Avalonia;
using Avalonia.Headless;

[assembly: AvaloniaTestApplication(typeof(Dn42Daemon.Frontend.Tests.TestAppBuilder))]

namespace Dn42Daemon.Frontend.Tests
{
    public static class TestAppBuilder
    {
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
