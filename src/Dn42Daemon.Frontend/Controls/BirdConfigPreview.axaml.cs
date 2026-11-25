using Avalonia.Controls;

namespace Dn42Daemon.Frontend.Controls
{
    /// <summary>
    /// Read-only Bird configuration preview card. Assign a
    /// <see cref="ViewModels.BirdPreviewViewModel"/> to the <see cref="StyledElement.DataContext"/>
    /// and call <see cref="ViewModels.BirdPreviewViewModel.Refresh"/> (or let the user press
    /// "刷新预览") whenever the underlying project, node or drafts change. The card shows the
    /// generated bird.conf, its SHA-256, the effective state hash, block/file/draft counts,
    /// warnings and a friendly error state.
    /// </summary>
    /// <example>
    /// <code>
    /// &lt;controls:BirdConfigPreview DataContext="{Binding Preview}" /&gt;
    /// </code>
    /// </example>
    public partial class BirdConfigPreview : UserControl
    {
        /// <summary>
        /// Initializes a new instance of the BirdConfigPreview class.
        /// </summary>
        public BirdConfigPreview()
        {
            InitializeComponent();
        }
    }
}
