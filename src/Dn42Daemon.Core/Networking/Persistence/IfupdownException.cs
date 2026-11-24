namespace Dn42Daemon.Core.Networking.Persistence
{
    public sealed class IfupdownException : Exception
    {
        public IfupdownException(string message)
            : base(message)
        {
        }

        public IfupdownException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }
}
