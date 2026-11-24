using Avalonia.Controls;
using Dn42Daemon.Frontend.Services;

namespace Dn42Daemon.Frontend.Views
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            Opened += (_, _) => WindowChrome.ApplyTheme(this);
            ActualThemeVariantChanged += (_, _) => WindowChrome.ApplyTheme(this);
        }
    }
}
