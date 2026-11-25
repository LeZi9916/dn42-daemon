namespace Dn42Daemon.Core.Networking.Persistence
{
    /// <summary>
    /// Represents the Ifupdown exception.
    /// </summary>
    public sealed class IfupdownException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the IfupdownException class.
        /// </summary>
        /// <param name="message">The message.</param>
        public IfupdownException(string message)
            : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance of the IfupdownException class.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="innerException">The inner exception.</param>
        public IfupdownException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
