using Avalonia;

namespace Dn42Daemon.Frontend
{
    /// <summary>
    /// Represents program.
    /// </summary>
    internal static class Program
    {
        /// <summary>
        /// Performs main.
        /// </summary>
        /// <param name="args">The arguments supplied to the operation.</param>
        [STAThread]
        public static void Main(string[] args)
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }

        /// <summary>
        /// Builds the avalonia App.
        /// </summary>
        /// <returns>The resulting app Builder.</returns>
        public static AppBuilder BuildAvaloniaApp()
        {
            return AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .WithInterFont()
                .LogToTrace();
        }
    }
}
