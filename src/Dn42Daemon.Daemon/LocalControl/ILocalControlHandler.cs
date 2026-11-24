namespace Dn42Daemon.Daemon.LocalControl
{
    public interface ILocalControlHandler
    {
        Task<LocalControlResponse> HandleAsync(LocalControlRequest request, CancellationToken cancellationToken);
    }

    public sealed class NoopLocalControlHandler : ILocalControlHandler
    {
        public Task<LocalControlResponse> HandleAsync(LocalControlRequest request, CancellationToken cancellationToken)
        {
            return Task.FromResult(new LocalControlResponse
            {
                Success = false,
                Message = "Local control handler is not initialized yet."
            });
        }
    }
}
