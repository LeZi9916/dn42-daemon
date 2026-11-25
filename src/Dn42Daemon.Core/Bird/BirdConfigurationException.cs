namespace Dn42Daemon.Core.Bird
{
    /// <summary>
    /// Represents the Bird configuration exception.
    /// </summary>
    public sealed class BirdConfigurationException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the BirdConfigurationException class.
        /// </summary>
        /// <param name="message">The message.</param>
        public BirdConfigurationException(string message)
            : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance of the BirdConfigurationException class.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="innerException">The inner exception.</param>
        public BirdConfigurationException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
