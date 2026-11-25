namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Defines the contract for inetwork rollback executor.
    /// </summary>
    public interface INetworkRollbackExecutor
    {
        /// <summary>
        /// Executes the type.
        /// </summary>
        /// <param name="commands">The commands.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        Task<NetworkRollbackResult> ExecuteAsync(
            IReadOnlyList<NetworkCommand> commands,
            CancellationToken cancellationToken = default);
    }

    /// <summary>
    /// Represents the Network rollback result.
    /// </summary>
    public sealed class NetworkRollbackResult
    {
        /// <summary>
        /// Gets or initializes the executed.
        /// </summary>
        public int Executed { get; init; }

        /// <summary>
        /// Gets or initializes the failures.
        /// </summary>
        public List<string> Failures { get; init; } = [];

        /// <summary>
        /// Gets the succeeded.
        /// </summary>
        public bool Succeeded => Failures.Count == 0;
    }
}
