using Microsoft.Extensions.Logging;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Daemon.LocalControl
{
    /// <summary>
    /// Hosts the local control Unix domain socket on Linux.
    /// </summary>
    public sealed partial class ControlSocketServer : IAsyncDisposable
    {
        /// <summary>
        /// The path of the Unix domain socket.
        /// </summary>
        private readonly string _socketPath;

        /// <summary>
        /// The handler invoked for incoming requests.
        /// </summary>
        private readonly ILocalControlHandler _handler;

        /// <summary>
        /// The logger used to report control socket failures.
        /// </summary>
        private readonly ILogger<ControlSocketServer> _logger;

        /// <summary>
        /// The source used to signal server shutdown.
        /// </summary>
        private readonly CancellationTokenSource _shutdown = new();

        /// <summary>
        /// The listening socket, or null when the server has not started.
        /// </summary>
        private Socket? _listener;

        /// <summary>
        /// The accept loop task, or null when the server has not started.
        /// </summary>
        private Task? _acceptTask;

        /// <summary>
        /// Initializes a new instance of the <see cref="ControlSocketServer"/> class.
        /// </summary>
        /// <param name="socketPath">The path of the Unix domain socket.</param>
        /// <param name="handler">The handler invoked for incoming requests.</param>
        /// <param name="logger">The logger used to report failures.</param>
        /// <exception cref="ArgumentException">Thrown when <paramref name="socketPath"/> is empty or whitespace.</exception>
        public ControlSocketServer(
            string socketPath,
            ILocalControlHandler handler,
            ILogger<ControlSocketServer> logger)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
            _socketPath = socketPath;
            _handler = handler;
            _logger = logger;
        }

        /// <summary>
        /// Starts listening for local control connections on Linux.
        /// </summary>
        /// <param name="cancellationToken">Token used to cancel the startup.</param>
        /// <returns>A task that completes once the listener has started.</returns>
        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (!OperatingSystem.IsLinux())
            {
                LogNonLinux(_logger);
                return Task.CompletedTask;
            }

            var directory = Path.GetDirectoryName(_socketPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (File.Exists(_socketPath))
            {
                File.Delete(_socketPath);
            }

            var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
            listener.Listen(16);
            if (OperatingSystem.IsLinux())
            {
                File.SetUnixFileMode(_socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            _listener = listener;
            _acceptTask = Task.Run(() => AcceptLoopAsync(_shutdown.Token), CancellationToken.None);
            return Task.CompletedTask;
        }

        /// <summary>
        /// Stops the listener, drains the accept loop and removes the socket file.
        /// </summary>
        /// <returns>A task that completes when the server has been disposed.</returns>
        public async ValueTask DisposeAsync()
        {
            _shutdown.Cancel();
            try
            {
                _listener?.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }

            if (_acceptTask is not null)
            {
                try
                {
                    await _acceptTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                }
            }

            if (File.Exists(_socketPath))
            {
                try
                {
                    File.Delete(_socketPath);
                }
                catch (IOException)
                {
                }
            }

            _shutdown.Dispose();
        }

        /// <summary>
        /// Accepts client connections until shutdown is requested.
        /// </summary>
        /// <param name="cancellationToken">Token used to stop the accept loop.</param>
        /// <returns>A task that completes when the accept loop ends.</returns>
        private async Task AcceptLoopAsync(CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                Socket client;
                try
                {
                    client = await _listener!.AcceptAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (SocketException exception)
                {
                    LogAcceptFailed(_logger, exception);
                    continue;
                }

                _ = Task.Run(() => HandleClientAsync(client, cancellationToken), CancellationToken.None);
            }
        }

        /// <summary>
        /// Reads a single request from a client, dispatches it and writes the response.
        /// </summary>
        /// <param name="client">The connected client socket.</param>
        /// <param name="cancellationToken">Token used to cancel request handling.</param>
        /// <returns>A task that completes when the client connection has been handled.</returns>
        private async Task HandleClientAsync(Socket client, CancellationToken cancellationToken)
        {
            await using var stream = new NetworkStream(client, ownsSocket: true);
            using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

            try
            {
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(line))
                {
                    return;
                }

                var requestType = LocalControlJsonContext.Default.GetTypeInfo(typeof(LocalControlRequest)) as JsonTypeInfo<LocalControlRequest>
                    ?? throw new InvalidOperationException("Local control request type info is missing.");
                var request = JsonSerializer.Deserialize(line, requestType);
                if (request is null)
                {
                    await WriteResponseAsync(writer, new LocalControlResponse
                    {
                        Success = false,
                        Message = "Invalid local control request."
                    }, cancellationToken).ConfigureAwait(false);
                    return;
                }

                var response = await _handler.HandleAsync(request, cancellationToken).ConfigureAwait(false);
                await WriteResponseAsync(writer, response, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                LogRequestFailed(_logger, exception);
                try
                {
                    await WriteResponseAsync(writer, new LocalControlResponse
                    {
                        Success = false,
                        Message = "Local control request failed."
                    }, cancellationToken).ConfigureAwait(false);
                }
                catch (IOException)
                {
                }
            }
        }

        /// <summary>
        /// Serializes and writes a local control response to the client stream.
        /// </summary>
        /// <param name="writer">The stream writer connected to the client.</param>
        /// <param name="response">The response to write.</param>
        /// <param name="cancellationToken">Token used to cancel the write.</param>
        /// <returns>A task that completes when the response has been written.</returns>
        /// <exception cref="InvalidOperationException">Thrown when the response JSON type information is missing.</exception>
        private static async Task WriteResponseAsync(
            StreamWriter writer,
            LocalControlResponse response,
            CancellationToken cancellationToken)
        {
            var typeInfo = LocalControlJsonContext.Default.GetTypeInfo(typeof(LocalControlResponse)) as JsonTypeInfo<LocalControlResponse>
                ?? throw new InvalidOperationException("Local control response type info is missing.");
            var line = JsonSerializer.Serialize(response, typeInfo);
            await writer.WriteLineAsync(line.AsMemory(), cancellationToken).ConfigureAwait(false);
        }

        /// <summary>
        /// Logs that the local control socket is unavailable on the current platform.
        /// </summary>
        /// <param name="logger">The logger used to write the entry.</param>
        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Warning,
            Message = "Local control socket is only available on Linux.")]
        private static partial void LogNonLinux(ILogger logger);

        /// <summary>
        /// Logs a failure while accepting a local control connection.
        /// </summary>
        /// <param name="logger">The logger used to write the entry.</param>
        /// <param name="exception">The exception that caused the failure.</param>
        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "Control socket accept failed.")]
        private static partial void LogAcceptFailed(ILogger logger, Exception exception);

        /// <summary>
        /// Logs a failure while handling a local control request.
        /// </summary>
        /// <param name="logger">The logger used to write the entry.</param>
        /// <param name="exception">The exception that caused the failure.</param>
        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "Local control request failed.")]
        private static partial void LogRequestFailed(ILogger logger, Exception exception);
    }
}
