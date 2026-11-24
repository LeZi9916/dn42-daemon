using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Bird
{
    public sealed class BirdReloader
    {
        private readonly IProcessRunner _processRunner;
        private readonly string _birdCtlBinary;
        private readonly TimeSpan _timeout;

        public BirdReloader(IProcessRunner processRunner, string birdCtlBinary, TimeSpan timeout)
        {
            _processRunner = processRunner;
            _birdCtlBinary = birdCtlBinary;
            _timeout = timeout;
        }

        public async Task<ProcessResult> ReloadAsync(CancellationToken cancellationToken)
        {
            var result = await _processRunner.RunAsync(
                _birdCtlBinary,
                ["configure"],
                _timeout,
                null,
                cancellationToken).ConfigureAwait(false);

            if (result.ExitCode == 0 && !result.TimedOut)
            {
                return result;
            }

            throw new BirdConfigurationException(
                $"birdc configure failed (exit {result.ExitCode}): {result.StandardError}{result.StandardOutput}");
        }
    }
}
