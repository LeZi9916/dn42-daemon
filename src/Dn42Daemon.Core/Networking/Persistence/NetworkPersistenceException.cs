namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Provides the managed-file marker shared by every persistence backend.
/// </summary>
public static class NetworkPersistenceManagedHeader
{
    /// <summary>
    /// The marker written into every generated file.
    /// </summary>
    public const string Value = "# Managed by dn42-daemon";
}

/// <summary>
/// Represents a failure raised by a network persistence backend.
/// </summary>
public sealed class NetworkPersistenceException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="NetworkPersistenceException"/> class.
    /// </summary>
    /// <param name="message">The error message.</param>
    public NetworkPersistenceException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="NetworkPersistenceException"/> class.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused the failure.</param>
    public NetworkPersistenceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
