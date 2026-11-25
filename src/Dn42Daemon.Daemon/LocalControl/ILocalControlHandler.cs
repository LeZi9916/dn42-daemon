namespace Dn42Daemon.Daemon.LocalControl
{
    /// <summary>
    /// Defines a handler for local control socket requests.
    /// </summary>
    public interface ILocalControlHandler
    {
        /// <summary>
        /// Handles a local control request and produces a response.
        /// </summary>
        /// <param name="request">The request to handle.</param>
        /// <param name="cancellationToken">Token used to cancel the operation.</param>
        /// <returns>A task that resolves to the response for the request.</returns>
        Task<LocalControlResponse> HandleAsync(LocalControlRequest request, CancellationToken cancellationToken);
    }

    /// <summary>
    /// A local control handler that reports that no real handler has been initialized.
    /// </summary>
    public sealed class NoopLocalControlHandler : ILocalControlHandler
    {
        /// <inheritdoc />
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
