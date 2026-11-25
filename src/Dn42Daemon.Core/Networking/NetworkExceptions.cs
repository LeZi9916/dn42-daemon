namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Represents the Network management exception.
    /// </summary>
    public class NetworkManagementException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the NetworkManagementException class.
        /// </summary>
        /// <param name="message">The message.</param>
        public NetworkManagementException(string message)
            : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance of the NetworkManagementException class.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="innerException">The inner exception.</param>
        public NetworkManagementException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    /// <summary>
    /// Represents the Network validation exception.
    /// </summary>
    public sealed class NetworkValidationException : NetworkManagementException
    {
        /// <summary>
        /// Initializes a new instance of the NetworkValidationException class.
        /// </summary>
        /// <param name="message">The message.</param>
        public NetworkValidationException(string message)
            : base(message)
        {
        }
    }
}
