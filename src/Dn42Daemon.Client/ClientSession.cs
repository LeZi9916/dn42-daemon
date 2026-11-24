namespace Dn42Daemon.Client
{
    internal sealed class ClientSession
    {
        public required byte[] SessionId { get; init; }

        public required byte[] RequestKey { get; init; }

        public required byte[] ResponseKey { get; init; }

        public long NextRequestCounter { get; set; }

        public long NextResponseCounter { get; set; }
    }
}
