using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>Represents one variable declaration in a Peer template draft.</summary>
/// <param name="owner">The draft collection containing the row.</param>
public sealed partial class PeerTemplateVariableRow(
    ObservableCollection<PeerTemplateVariableRow> owner) : ObservableObject
{
    /// <summary>The variable name.</summary>
    [ObservableProperty]
    private string _name = string.Empty;

    /// <summary>Whether the template supplies a fallback value.</summary>
    [ObservableProperty]
    private bool _hasDefault;

    /// <summary>The fallback expression or literal.</summary>
    [ObservableProperty]
    private string _defaultValue = string.Empty;

    /// <summary>Removes the row from the draft.</summary>
    [RelayCommand]
    private void Remove()
    {
        owner.Remove(this);
    }
}
