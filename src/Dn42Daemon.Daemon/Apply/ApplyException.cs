namespace Dn42Daemon.Daemon.Apply
{
    public sealed class ApplyException : Exception
    {
        public ApplyException(string code, string message)
            : base(message)
        {
            Code = code;
        }

        public ApplyException(string code, string message, Exception innerException)
            : base(message, innerException)
        {
            Code = code;
        }

        public string Code { get; }
    }
}
