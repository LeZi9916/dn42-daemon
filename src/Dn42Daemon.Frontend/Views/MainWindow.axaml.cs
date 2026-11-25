using Avalonia.Controls;
using Dn42Daemon.Frontend.Services;

namespace Dn42Daemon.Frontend.Views
{
    /// <summary>
    /// Window that displays main.
    /// </summary>
    public partial class MainWindow : Window
    {
        /// <summary>
        /// Initializes a new instance of the MainWindow class.
        /// </summary>
        public MainWindow()
        {
            InitializeComponent();
            Opened += (_, _) => WindowChrome.ApplyTheme(this);
            ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
        }
    }
}
