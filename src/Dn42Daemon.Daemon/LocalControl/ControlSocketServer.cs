using Microsoft.Extensions.Logging;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Daemon.LocalControl
{
    public sealed partial class ControlSocketServer : IAsyncDisposable
    {
        private readonly string _socketPath;
        private readonly ILocalControlHandler _handler;
        private readonly ILogger<ControlSocketServer> _logger;
        private readonly CancellationTokenSource _shutdown = new();
        private Socket? _listener;
        private Task? _acceptTask;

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

        [LoggerMessage(
            EventId = 1,
            Level = LogLevel.Warning,
            Message = "Local control socket is only available on Linux.")]
        private static partial void LogNonLinux(ILogger logger);

        [LoggerMessage(
            EventId = 2,
            Level = LogLevel.Warning,
            Message = "Control socket accept failed.")]
        private static partial void LogAcceptFailed(ILogger logger, Exception exception);

        [LoggerMessage(
            EventId = 3,
            Level = LogLevel.Warning,
            Message = "Local control request failed.")]
        private static partial void LogRequestFailed(ILogger logger, Exception exception);
    }
}
