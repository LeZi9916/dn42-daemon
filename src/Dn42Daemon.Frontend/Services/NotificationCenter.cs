using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;

namespace Dn42Daemon.Frontend.Services;

/// <summary>Describes the presentation and lifetime of an operation notification.</summary>
public enum NotificationSeverity
{
    /// <summary>An informational message with a timed dismissal.</summary>
    Information,

    /// <summary>A successful result with a timed dismissal.</summary>
    Success,

    /// <summary>A warning that remains visible until dismissed.</summary>
    Warning,

    /// <summary>An error that remains visible until dismissed.</summary>
    Error
}

/// <summary>Publishes short operation feedback to the workspace notification host.</summary>
public interface INotificationPublisher
{
    /// <summary>Publishes an operation result using the workspace UI thread.</summary>
    /// <param name="source">The user-facing workspace or command group.</param>
    /// <param name="message">The result to display.</param>
    /// <param name="severity">The presentation and dismissal behavior.</param>
    void Publish(string source, string message, NotificationSeverity severity);
}

/// <summary>Represents an operation notification and its dismiss action.</summary>
public sealed class WorkspaceNotification
{
    /// <summary>Creates a notification to display in the workspace.</summary>
    /// <param name="source">The originating workspace or command group.</param>
    /// <param name="message">The operation result.</param>
    /// <param name="severity">The result's severity.</param>
    /// <param name="dismiss">The action that dismisses this item.</param>
    internal WorkspaceNotification(string source, string message, NotificationSeverity severity, Action<WorkspaceNotification> dismiss)
    {
        Source = source;
        Message = message;
        Severity = severity;
        DismissCommand = new RelayCommand(() => dismiss(this));
    }

    /// <summary>Gets the origin of the result.</summary>
    public string Source { get; }

    /// <summary>Gets the result message.</summary>
    public string Message { get; }

    /// <summary>Gets an accessible label combining severity and origin.</summary>
    public string Heading => Severity switch
    {
        NotificationSeverity.Success => Source + " · 成功",
        NotificationSeverity.Warning => Source + " · 警告",
        NotificationSeverity.Error => Source + " · 错误",
        _ => Source
    };

    /// <summary>Gets the severity of the result.</summary>
    public NotificationSeverity Severity { get; }

    /// <summary>Gets whether to use the success appearance.</summary>
    public bool IsSuccess => Severity == NotificationSeverity.Success;

    /// <summary>Gets whether to use the warning appearance.</summary>
    public bool IsWarning => Severity == NotificationSeverity.Warning;

    /// <summary>Gets whether to use the error appearance.</summary>
    public bool IsError => Severity == NotificationSeverity.Error;

    /// <summary>Gets the user action for dismissing this notification.</summary>
    public IRelayCommand DismissCommand { get; }
}

/// <summary>Owns the visible sidebar notifications for one workspace window.</summary>
public sealed class NotificationCenter : INotificationPublisher, IDisposable
{
    /// <summary>The maximum number of cards rendered at a time.</summary>
    private const int VisibleLimit = 3;

    /// <summary>Visible notifications bound by the main window.</summary>
    private readonly ObservableCollection<WorkspaceNotification> _visible = [];

    /// <summary>Notifications waiting for a place in the host.</summary>
    private readonly Queue<WorkspaceNotification> _pending = new();

    /// <summary>Cancels timed notifications when the owning window closes.</summary>
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>Whether the window and notification host have shut down.</summary>
    private bool _disposed;

    /// <summary>Creates a notification center for the main window.</summary>
    public NotificationCenter()
    {
        Visible = new ReadOnlyObservableCollection<WorkspaceNotification>(_visible);
    }

    /// <summary>Gets the cards currently shown by the workspace host.</summary>
    public ReadOnlyObservableCollection<WorkspaceNotification> Visible { get; }

    /// <inheritdoc />
    public void Publish(string source, string message, NotificationSeverity severity)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            UiThread.Post(() => Enqueue(source, message, severity));
        }
    }

    /// <summary>Coalesces duplicates and shows or queues the notification.</summary>
    /// <param name="source">The origin of the operation result.</param>
    /// <param name="message">The operation result.</param>
    /// <param name="severity">The presentation and dismissal behavior.</param>
    private void Enqueue(string source, string message, NotificationSeverity severity)
    {
        if (_disposed || _visible.Concat(_pending).Any(item =>
                item.Source == source && item.Message == message && item.Severity == severity))
        {
            return;
        }

        var notice = new WorkspaceNotification(source, message, severity, Dismiss);
        if (_visible.Count == VisibleLimit)
        {
            _pending.Enqueue(notice);
            return;
        }

        Show(notice);
    }

    /// <summary>Shows a card and starts its lifetime when appropriate.</summary>
    /// <param name="notice">The card to show.</param>
    private void Show(WorkspaceNotification notice)
    {
        _visible.Add(notice);
        if (notice.Severity is NotificationSeverity.Information or NotificationSeverity.Success)
        {
            _ = ExpireAsync(notice, _lifetime.Token);
        }
    }

    /// <summary>Removes a visible card after its five-second lifetime.</summary>
    /// <param name="notice">The card to remove.</param>
    /// <param name="cancellationToken">Cancels expiry when the window closes.</param>
    /// <returns>The expiry task.</returns>
    private async Task ExpireAsync(WorkspaceNotification notice, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            UiThread.Post(() => Dismiss(notice));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Dismisses a card and opens the next queued card if present.</summary>
    /// <param name="notice">The card being dismissed.</param>
    private void Dismiss(WorkspaceNotification notice)
    {
        if (!_disposed && _visible.Remove(notice) && _pending.TryDequeue(out var next))
        {
            Show(next);
        }
    }

    /// <summary>Stops timers and clears the workspace notification queue.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        _pending.Clear();
        _visible.Clear();
    }
}
