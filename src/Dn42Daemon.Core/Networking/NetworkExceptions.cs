namespace Dn42Daemon.Core.Networking
{
    public class NetworkManagementException : Exception
    {
        public NetworkManagementException(string message)
            : base(message)
        {
        }

        public NetworkManagementException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    public sealed class NetworkValidationException : NetworkManagementException
    {
        public NetworkValidationException(string message)
            : base(message)
        {
        }
    }
}
