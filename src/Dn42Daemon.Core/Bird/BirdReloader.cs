using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Core.Bird;

/// <summary>
/// Represents the Bird reloader.
/// </summary>
public sealed class BirdReloader
{
    /// <summary>
    /// Stores the  process runner.
    /// </summary>
    private readonly IProcessRunner _processRunner;
    /// <summary>
    /// Stores the  bird ctl binary.
    /// </summary>
    private readonly string _birdCtlBinary;
    /// <summary>
    /// Stores the  timeout.
    /// </summary>
    private readonly TimeSpan _timeout;

    /// <summary>Stores the optional BIRD control socket.</summary>
    private readonly string? _socketPath;

    /// <summary>
    /// Initializes a new instance of the BirdReloader class.
    /// </summary>
    /// <param name="processRunner">The process runner.</param>
    /// <param name="birdCtlBinary">The bird ctl binary.</param>
    /// <param name="timeout">The timeout.</param>
    public BirdReloader(IProcessRunner processRunner, string birdCtlBinary, TimeSpan timeout)
        : this(processRunner, birdCtlBinary, timeout, null)
    {
    }

    /// <summary>Creates a reloader for a specific BIRD control socket.</summary>
    /// <param name="processRunner">The runner for birdc.</param>
    /// <param name="birdCtlBinary">The path to birdc.</param>
    /// <param name="timeout">The deadline for the reload command.</param>
    /// <param name="socketPath">The control socket, or null to let birdc use its default.</param>
    public BirdReloader(IProcessRunner processRunner, string birdCtlBinary, TimeSpan timeout, string? socketPath)
    {
        _processRunner = processRunner;
        _birdCtlBinary = birdCtlBinary;
        _timeout = timeout;
        _socketPath = socketPath;
    }

    /// <summary>
    /// Reloads the bird reloader.
    /// </summary>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
    /// <exception cref="BirdConfigurationException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
    public async Task<ProcessResult> ReloadAsync(CancellationToken cancellationToken)
    {
        var result = await _processRunner.RunAsync(
            _birdCtlBinary,
            _socketPath is null ? ["configure"] : ["-s", _socketPath, "configure"],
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
