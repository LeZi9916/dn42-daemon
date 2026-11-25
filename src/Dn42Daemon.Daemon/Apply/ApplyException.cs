namespace Dn42Daemon.Daemon.Apply
{
    /// <summary>
    /// Represents an apply operation failure with a machine-readable error code.
    /// </summary>
    public sealed class ApplyException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="ApplyException"/> class.
        /// </summary>
        /// <param name="code">The machine-readable error code.</param>
        /// <param name="message">The human-readable error message.</param>
        public ApplyException(string code, string message)
            : base(message)
        {
            Code = code;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="ApplyException"/> class with an inner exception.
        /// </summary>
        /// <param name="code">The machine-readable error code.</param>
        /// <param name="message">The human-readable error message.</param>
        /// <param name="innerException">The exception that caused this failure.</param>
        public ApplyException(string code, string message, Exception innerException)
            : base(message, innerException)
        {
            Code = code;
        }

        /// <summary>
        /// Gets the machine-readable error code.
        /// </summary>
        public string Code { get; }
    }
}
