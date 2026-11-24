namespace Dn42Daemon.Core.Networking
{
    public interface INetworkRollbackExecutor
    {
        Task<NetworkRollbackResult> ExecuteAsync(
            IReadOnlyList<NetworkCommand> commands,
            CancellationToken cancellationToken = default);
    }

    public sealed class NetworkRollbackResult
    {
        public int Executed { get; init; }

        public List<string> Failures { get; init; } = [];

        public bool Succeeded => Failures.Count == 0;
    }
}
