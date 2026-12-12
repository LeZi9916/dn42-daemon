using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Process;

namespace Dn42Daemon.Daemon.Bird;

/// <summary>
/// Controls the distributor's BIRD service through the host init system.
/// </summary>
internal sealed class BirdService
{
    /// <summary>Deadline for a service manager request.</summary>
    private static readonly TimeSpan s_serviceTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The runner used to invoke the init system.</summary>
    private readonly IProcessRunner _runner;

    /// <summary>Whether the host uses systemd instead of OpenRC.</summary>
    private readonly bool _useSystemd;

    /// <summary>Creates a client for the host init system.</summary>
    /// <param name="runner">The runner used for service commands.</param>
    /// <param name="useSystemd">Whether to use systemctl instead of rc-service.</param>
    internal BirdService(IProcessRunner runner, bool useSystemd)
    {
        _runner = runner;
        _useSystemd = useSystemd;
    }

    /// <summary>Checks whether the BIRD service is running.</summary>
    /// <param name="cancellationToken">Token that cancels the status query.</param>
    /// <returns>True when the service manager reports BIRD is running.</returns>
    /// <exception cref="BirdConfigurationException">The service status could not be determined.</exception>
    /// <exception cref="OperationCanceledException">The status query was canceled.</exception>
    internal async Task<bool> IsRunningAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            ["is-active", "--quiet", "bird.service"], ["bird", "status"], cancellationToken).ConfigureAwait(false);
        return result.ExitCode switch
        {
            0 => true,
            3 => false,
            1 when !_useSystemd => false, // OpenRC reports a crashed service as 1.
            _ => throw new BirdConfigurationException($"Could not determine BIRD service status (exit {result.ExitCode}).")
        };
    }

    /// <summary>Starts BIRD through the service manager.</summary>
    /// <param name="cancellationToken">Token that cancels waiting for the service manager.</param>
    /// <returns>A task completing when the service manager reports a successful start.</returns>
    /// <exception cref="BirdConfigurationException">The service failed to start or the request timed out.</exception>
    /// <exception cref="OperationCanceledException">The start request was canceled.</exception>
    internal async Task StartAsync(CancellationToken cancellationToken)
    {
        var result = await RunAsync(
            ["start", "bird.service"], ["bird", "start"], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new BirdConfigurationException($"Could not start the BIRD service (exit {result.ExitCode}). Check the BIRD service log.");
        }
    }

    /// <summary>Runs the command for the host init system with a bounded wait.</summary>
    /// <param name="systemdArguments">Arguments for systemctl.</param>
    /// <param name="openRcArguments">Arguments for rc-service.</param>
    /// <param name="cancellationToken">Token that cancels waiting for the command.</param>
    /// <returns>The exit status and output of the command.</returns>
    /// <exception cref="BirdConfigurationException">The service manager request timed out.</exception>
    /// <exception cref="OperationCanceledException">The request was canceled.</exception>
    private async Task<ProcessResult> RunAsync(
        IReadOnlyList<string> systemdArguments, IReadOnlyList<string> openRcArguments, CancellationToken cancellationToken)
    {
        var result = await _runner.RunAsync(
            _useSystemd ? "/usr/bin/systemctl" : "/sbin/rc-service",
            _useSystemd ? systemdArguments : openRcArguments,
            s_serviceTimeout, null, cancellationToken).ConfigureAwait(false);
        if (result.TimedOut)
        {
            throw new BirdConfigurationException("The BIRD service manager request timed out.");
        }

        return result;
    }
}
