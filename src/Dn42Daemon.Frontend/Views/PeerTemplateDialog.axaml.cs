using Avalonia.Controls;

namespace Dn42Daemon.Frontend.Views;

/// <summary>Hosts the editable draft and closes without committing on cancellation.</summary>
public partial class PeerTemplateDialog : Window
{
    /// <summary>Initializes the peer authoring dialog.</summary>
    public PeerTemplateDialog()
    {
        InitializeComponent();
    }
}
