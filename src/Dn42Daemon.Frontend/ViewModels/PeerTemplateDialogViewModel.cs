using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>Represents a draft edited in the Peer template dialog.</summary>
public abstract partial class PeerTemplateDialogViewModel : ObservableObject
{
    /// <summary>Raised when the dialog should close.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Closes the dialog without accepting the draft.</summary>
    [RelayCommand]
    private void Cancel()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Closes the dialog after a draft has been applied.</summary>
    protected void Accept()
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
