using Dn42Daemon.Contracts.Models;
using Microsoft.Extensions.Logging;

namespace Dn42Daemon.Daemon.Apply
{
    /// <summary>
    /// Periodically reconciles the applied state with managed network and Bird resources.
    /// The service repairs drift that is safe to repair automatically and logs each cycle outcome.
    /// </summary>
    public sealed partial class ReconcileService : IAsyncDisposable
    {
        /// <summary>
        /// Coordinator that performs the actual drift repair.
        /// </summary>
        private readonly ApplyCoordinator _apply;
        /// <summary>
        /// Minimum interval between automatic reconcile cycles.
        /// </summary>
        private readonly TimeSpan _interval;
        /// <summary>
        /// Logger used for reconcile outcomes and loop failures.
        /// </summary>
        private readonly ILogger<ReconcileService> _logger;
        /// <summary>
        /// Cancellation source that stops the periodic reconcile loop during disposal.
        /// </summary>
        private readonly CancellationTokenSource _cts = new();
        /// <summary>
        /// Background reconcile loop, or null when the service has not been started.
        /// </summary>
        private Task? _loop;

        /// <summary>
        /// Initializes the periodic reconcile service.
        /// </summary>
        /// <param name="apply">Coordinator used to reconcile applied state.</param>
        /// <param name="configuration">Daemon configuration that supplies the reconcile interval.</param>
        /// <param name="logger">Logger used for reconcile diagnostics.</param>
        /// <exception cref="ArgumentNullException">A required argument is null.</exception>
        public ReconcileService(
            ApplyCoordinator apply,
            DaemonConfiguration configuration,
            ILogger<ReconcileService> logger)
        {
            ArgumentNullException.ThrowIfNull(apply);
            ArgumentNullException.ThrowIfNull(configuration);
            ArgumentNullException.ThrowIfNull(logger);
            _apply = apply;
            _interval = TimeSpan.FromSeconds(Math.Max(5, configuration.Network.ReconcileSeconds));
            _logger = logger;
        }

        /// <summary>
        /// Starts the periodic reconcile loop if it has not already been started.
        /// </summary>
        public void Start()
        {
            _loop ??= RunAsync(_cts.Token);
        }

        /// <summary>
        /// Runs one reconcile cycle and logs whether drift was repaired.
        /// </summary>
        /// <param name="cancellationToken">Token that cancels the reconcile operation.</param>
        /// <returns>A task that completes after one reconcile cycle.</returns>
        /// <exception cref="OperationCanceledException">The reconcile operation is canceled.</exception>
        public async Task RunOnceAsync(CancellationToken cancellationToken)
        {
            var changed = await _apply.ReconcileAsync("reconciler", cancellationToken).ConfigureAwait(false);
            LogReconcileResult(changed);
        }

        /// <summary>
        /// Runs reconcile cycles until cancellation is requested.
        /// Individual cycle failures are logged and do not stop the loop.
        /// </summary>
        /// <param name="cancellationToken">Token that stops the periodic timer.</param>
        /// <returns>A task that completes when the loop is stopped.</returns>
        /// <exception cref="OperationCanceledException">The loop is stopped by cancellation.</exception>
        private async Task RunAsync(CancellationToken cancellationToken)
        {
            using var timer = new PeriodicTimer(_interval);
            try
            {
                while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
                {
                    try
                    {
                        var changed = await _apply.ReconcileAsync("reconciler", cancellationToken)
                            .ConfigureAwait(false);
                        LogReconcileResult(changed);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                    catch (Exception exception)
                    {
                        LogReconcileLoopFailed(_logger, exception);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }

        /// <summary>
        /// Stops the reconcile loop and releases its cancellation source.
        /// </summary>
        /// <returns>A value task that completes after the loop has stopped and resources are released.</returns>
        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync().ConfigureAwait(false);
            if (_loop is not null)
            {
                try
                {
                    await _loop.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            _cts.Dispose();
        }

        /// <summary>
        /// Records that an automatic reconcile cycle repaired managed drift.
        /// </summary>
        /// <param name="logger">Logger used to write the entry.</param>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "Periodic reconcile repaired managed drift.")]
        private static partial void LogReconciled(ILogger logger);

        /// <summary>
        /// Warns that an automatic reconcile cycle failed.
        /// </summary>
        /// <param name="logger">Logger used to write the entry.</param>
        /// <param name="exception">Exception raised by the failed cycle.</param>
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "Periodic reconcile failed.")]
        private static partial void LogReconcileLoopFailed(ILogger logger, Exception exception);

        /// <summary>
        /// Logs the outcome of a reconcile cycle at the appropriate level.
        /// Repairs are logged as information and routine cycles as debug output.
        /// </summary>
        /// <param name="changed">Whether the reconcile repaired any drift.</param>
        private void LogReconcileResult(bool changed)
        {
            if (changed)
            {
                LogReconciled(_logger);
            }
            else
            {
                LogNoChanges(_logger);
            }
        }

        /// <summary>
        /// Logs a routine reconcile cycle that required no repairs at debug level.
        /// </summary>
        /// <param name="logger">Logger used to write the entry.</param>
        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Debug,
            Message = "Periodic reconcile completed without repairs.")]
        private static partial void LogNoChanges(ILogger logger);
    }
}
