using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Dn42Daemon.Core.Bird;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>Lets a user choose the content for one conflicting source region.</summary>
/// <param name="conflict">The unresolved region to display.</param>
public sealed partial class PeerTemplateConflictRow(PeerTemplateConflict conflict) : ObservableObject
{
    /// <summary>Gets the stable conflict key for the pending update.</summary>
    public PeerConflictKey Key => conflict.Key;

    /// <summary>Gets the node, Peer and base line for the region.</summary>
    public string Label => $"{Key.NodeName} / {conflict.Title} · 原正文第 {conflict.Conflict.BaseLine} 行";

    /// <summary>Gets the template's suggested text.</summary>
    public string TemplateText => conflict.Conflict.TemplateText ?? string.Empty;

    /// <summary>Gets the peer's edited text.</summary>
    public string PeerText => conflict.Conflict.PeerText ?? string.Empty;

    /// <summary>Gets the resolution, with null indicating a deletion.</summary>
    public string? Resolution { get; private set; }

    /// <summary>Whether the user has explicitly selected a resolution.</summary>
    [ObservableProperty]
    private bool _isResolved;

    /// <summary>The manually merged version.</summary>
    [ObservableProperty]
    private string _editedText = string.Empty;

    /// <summary>Uses the template's version of this region.</summary>
    [RelayCommand]
    private void UseTemplate()
    {
        Resolve(conflict.Conflict.TemplateText);
    }

    /// <summary>Uses the peer's version of this region.</summary>
    [RelayCommand]
    private void UsePeer()
    {
        Resolve(conflict.Conflict.PeerText);
    }

    /// <summary>Uses the manually merged version.</summary>
    [RelayCommand]
    private void UseEdited()
    {
        Resolve(EditedText.Length == 0 ? null : EditedText);
    }

    /// <summary>Records a resolution for the next save attempt.</summary>
    /// <param name="text">The accepted source or null for a deletion.</param>
    private void Resolve(string? text)
    {
        Resolution = text;
        IsResolved = true;
    }
}
