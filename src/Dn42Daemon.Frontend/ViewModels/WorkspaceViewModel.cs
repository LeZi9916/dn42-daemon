using CommunityToolkit.Mvvm.ComponentModel;
using Dn42Daemon.Frontend.Services;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>Allows workspace commands to publish feedback independently of their views.</summary>
public abstract class WorkspaceViewModel : ObservableObject
{
    /// <summary>Gets or sets the publisher owned by the current workspace window.</summary>
    internal INotificationPublisher? NotificationPublisher { get; set; }

    /// <summary>Publishes the outcome of a user action.</summary>
    /// <param name="source">The user-facing workspace name.</param>
    /// <param name="message">The result of the action.</param>
    /// <param name="severity">The presentation and dismissal behavior.</param>
    protected void Notify(string source, string message, NotificationSeverity severity = NotificationSeverity.Success)
    {
        NotificationPublisher?.Publish(source, message, severity);
    }
}
