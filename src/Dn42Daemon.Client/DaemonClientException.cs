namespace Dn42Daemon.Client;

/// <summary>
/// Represents an error reported by a daemon or produced by the client while communicating with it.
/// </summary>
public sealed class DaemonClientException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DaemonClientException"/> class.
    /// </summary>
    /// <param name="code">The machine-readable error code reported by the daemon.</param>
    /// <param name="message">The human-readable error message.</param>
    public DaemonClientException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DaemonClientException"/> class with an inner exception.
    /// </summary>
    /// <param name="code">The machine-readable error code reported by the daemon.</param>
    /// <param name="message">The human-readable error message.</param>
    /// <param name="innerException">The exception that caused this error.</param>
    public DaemonClientException(string code, string message, Exception innerException)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>
    /// Gets the machine-readable error code associated with this exception.
    /// </summary>
    public string Code { get; }

    /// <summary>Gets the identifier to look up when the outcome of a write could not be determined.</summary>
    public string? OperationId { get; init; }
}
