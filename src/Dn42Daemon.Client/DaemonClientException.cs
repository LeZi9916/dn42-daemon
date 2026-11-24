namespace Dn42Daemon.Client
{
    public sealed class DaemonClientException : Exception
    {
        public DaemonClientException(string code, string message)
            : base(message)
        {
            Code = code;
        }

        public DaemonClientException(string code, string message, Exception innerException)
            : base(message, innerException)
        {
            Code = code;
        }

        public string Code { get; }
    }
}
