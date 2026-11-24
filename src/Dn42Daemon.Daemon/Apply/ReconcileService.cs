using Dn42Daemon.Contracts.Models;
using Microsoft.Extensions.Logging;

namespace Dn42Daemon.Daemon.Apply
{
    public sealed partial class ReconcileService : IAsyncDisposable
    {
        private readonly ApplyCoordinator _apply;
        private readonly TimeSpan _interval;
        private readonly ILogger<ReconcileService> _logger;
        private readonly CancellationTokenSource _cts = new();
        private Task? _loop;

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

        public void Start()
        {
            _loop ??= RunAsync(_cts.Token);
        }

        public async Task RunOnceAsync(CancellationToken cancellationToken)
        {
            await _apply.ReconcileAsync("reconciler", cancellationToken).ConfigureAwait(false);
        }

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
                        if (changed)
                        {
                            LogReconciled(_logger);
                        }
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

        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Information,
            Message = "Periodic reconcile repaired managed drift.")]
        private static partial void LogReconciled(ILogger logger);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "Periodic reconcile failed.")]
        private static partial void LogReconcileLoopFailed(ILogger logger, Exception exception);
    }
}
