namespace Dn42Daemon.Core.Bird
{
    public sealed class BirdConfigurationException : Exception
    {
        public BirdConfigurationException(string message)
            : base(message)
        {
        }

        public BirdConfigurationException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
