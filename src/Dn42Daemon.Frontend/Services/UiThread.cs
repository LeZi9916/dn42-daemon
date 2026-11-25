using Avalonia;
using Avalonia.Threading;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Marshals countdown timer updates to the UI thread. When no Avalonia application is running
    /// (unit tests) the action is executed inline.
    /// </summary>
    public static class UiThread
    {
        /// <summary>
        /// Performs post.
        /// </summary>
        /// <param name="action">The action.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public static void Post(Action action)
        {
            ArgumentNullException.ThrowIfNull(action);

            if (Application.Current is null)
            {
                action();
                return;
            }

            var dispatcher = Dispatcher.UIThread;
            if (dispatcher.CheckAccess())
            {
                action();
                return;
            }

            dispatcher.Post(action);
        }
    }
}
