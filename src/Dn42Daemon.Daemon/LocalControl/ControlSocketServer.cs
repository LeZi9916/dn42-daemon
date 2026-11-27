using Dn42Daemon.Daemon.Hosting;
using Microsoft.Extensions.Logging;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Dn42Daemon.Daemon.LocalControl;

/// <summary>
/// Hosts the local control Unix domain socket on Linux.
/// </summary>
public sealed partial class ControlSocketServer : IAsyncDisposable
{
    /// <summary>
    /// The maximum size of a local command before its newline delimiter.
    /// </summary>
    private const int MaxCommandCharacters = 4096;

    /// <summary>
    /// The maximum number of concurrent local command handlers.
    /// </summary>
    private const int MaxClients = 8;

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
    /// The lock that prevents another daemon from replacing the live control socket.
    /// </summary>
    private FileStream? _listenerLock;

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
        _socketPath = Path.GetFullPath(socketPath);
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

        cancellationToken.ThrowIfCancellationRequested();
        var directory = Path.GetDirectoryName(_socketPath)!;
        if (!Directory.Exists(directory))
        {
            LinuxLocalSecurity.VerifyRootDirectory(Path.GetDirectoryName(directory)!);
            Directory.CreateDirectory(directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        LinuxLocalSecurity.VerifyRootDirectory(directory);
        var listenerLock = new FileStream(_socketPath + ".lock", new FileStreamOptions
        {
            Mode = FileMode.OpenOrCreate,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite
        });
        var listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            SshApiSocket.RemoveStaleSocket(_socketPath);
            listener.Bind(new UnixDomainSocketEndPoint(_socketPath));
            File.SetUnixFileMode(_socketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            listener.Listen(16);
        }
        catch
        {
            listener.Dispose();
            listenerLock.Dispose();
            throw;
        }

        _listenerLock = listenerLock;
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

        try
        {
            if (OperatingSystem.IsLinux() && _listenerLock is not null)
            {
                SshApiSocket.RemoveStaleSocket(_socketPath);
            }
        }
        finally
        {
            _listenerLock?.Dispose();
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
        var active = new List<Task>(MaxClients);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                Socket client;
                try
                {
                    client = await _listener!.AcceptAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (SocketException exception) when (!cancellationToken.IsCancellationRequested)
                {
                    LogAcceptFailed(_logger, exception);
                    continue;
                }

                active.RemoveAll(static task => task.IsCompletedSuccessfully);
                if (active.Count >= MaxClients || !LinuxLocalSecurity.TryGetPeerUserId(client, out var uid) || uid != 0)
                {
                    client.Dispose();
                    continue;
                }

                active.Add(HandleClientAsync(client, cancellationToken));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (SocketException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            await Task.WhenAll(active).ConfigureAwait(false);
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
            using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            readTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            var line = await ReadCommandAsync(reader, readTimeout.Token).ConfigureAwait(false);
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
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
        }
    }

    /// <summary>
    /// Reads the single newline-delimited control message within the command size limit.
    /// </summary>
    /// <param name="reader">The reader connected to the local control client.</param>
    /// <param name="cancellationToken">The read deadline and shutdown token.</param>
    /// <returns>The complete command or null if the client sent no data.</returns>
    /// <exception cref="InvalidDataException">The command exceeds the limit or omits its delimiter.</exception>
    /// <exception cref="OperationCanceledException">A complete command did not arrive before cancellation.</exception>
    private static async Task<string?> ReadCommandAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var characters = new char[MaxCommandCharacters + 1];
        var offset = 0;
        while (offset < characters.Length)
        {
            var read = await reader.ReadAsync(characters.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0 && offset == 0)
            {
                return null;
            }

            if (read == 0)
            {
                break;
            }

            var newline = Array.IndexOf(characters, '\n', offset, read);
            if (newline >= 0)
            {
                return new string(characters, 0, newline);
            }

            offset += read;
        }

        throw new InvalidDataException("The local control command is too large or incomplete.");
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
