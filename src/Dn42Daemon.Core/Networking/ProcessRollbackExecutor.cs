using Dn42Daemon.Core.Process;
using System.ComponentModel;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Represents the Process rollback executor.
    /// </summary>
    public sealed class ProcessRollbackExecutor : INetworkRollbackExecutor
    {
        /// <summary>
        /// Stores the  runner.
        /// </summary>
        private readonly IProcessRunner _runner;
        /// <summary>
        /// Stores the  context.
        /// </summary>
        private readonly InterfaceApplyContext _context;

        /// <summary>
        /// Initializes a new instance of the ProcessRollbackExecutor class.
        /// </summary>
        /// <param name="runner">The runner.</param>
        /// <param name="context">The context.</param>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public ProcessRollbackExecutor(IProcessRunner runner, InterfaceApplyContext? context = null)
        {
            ArgumentNullException.ThrowIfNull(runner);
            _runner = runner;
            _context = context ?? InterfaceApplyContext.Default;
        }

        /// <summary>
        /// Executes the process rollback executor.
        /// </summary>
        /// <param name="commands">The commands.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
        /// <exception cref="NetworkManagementException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        public async Task<NetworkRollbackResult> ExecuteAsync(
            IReadOnlyList<NetworkCommand> commands,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(commands);

            var failures = new List<string>();
            var executed = 0;
            foreach (var command in commands)
            {
                ProcessResult result;
                try
                {
                    result = await _runner.RunAsync(
                        command.FileName,
                        command.Arguments,
                        _context.CommandTimeout,
                        null,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Win32Exception exception)
                {
                    if (!command.BestEffort)
                    {
                        throw new NetworkManagementException(
                            $"Unable to roll back with '{command.Display}': {exception.Message}",
                            exception);
                    }

                    failures.Add($"{command.Display}: {exception.Message}");
                    continue;
                }

                executed++;
                if (result.ExitCode == 0)
                {
                    continue;
                }

                var detail = $"{command.Display}: {ProcessOutput.Describe(result)}";
                if (!command.BestEffort)
                {
                    throw new NetworkManagementException($"Rollback command failed: {detail}");
                }

                failures.Add(detail);
            }

            return new NetworkRollbackResult { Executed = executed, Failures = failures };
        }
    }
}
