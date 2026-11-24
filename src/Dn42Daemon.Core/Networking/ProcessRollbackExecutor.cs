using Dn42Daemon.Core.Process;
using System.ComponentModel;

namespace Dn42Daemon.Core.Networking
{
    public sealed class ProcessRollbackExecutor : INetworkRollbackExecutor
    {
        private readonly IProcessRunner _runner;
        private readonly InterfaceApplyContext _context;

        public ProcessRollbackExecutor(IProcessRunner runner, InterfaceApplyContext? context = null)
        {
            ArgumentNullException.ThrowIfNull(runner);
            _runner = runner;
            _context = context ?? InterfaceApplyContext.Default;
        }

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
