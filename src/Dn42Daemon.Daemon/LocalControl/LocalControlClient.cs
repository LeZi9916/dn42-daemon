using Dn42Daemon.Daemon.Hosting;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Daemon.LocalControl;

/// <summary>
/// Sends requests to the daemon local control Unix domain socket.
/// </summary>
public static class LocalControlClient
{
    /// <summary>
    /// Sends a request to the local control socket and reads the response.
    /// </summary>
    /// <param name="socketPath">The path of the Unix domain socket.</param>
    /// <param name="request">The request to send.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    /// <returns>A task that resolves to the response from the daemon.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="socketPath"/> is empty or whitespace.</exception>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="request"/> is null.</exception>
    /// <exception cref="PlatformNotSupportedException">Thrown when the platform is not Linux.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the JSON type information is not registered.</exception>
    /// <exception cref="IOException">Thrown when the socket closes or the response cannot be parsed.</exception>
    public static async Task<LocalControlResponse> SendAsync(
        string socketPath,
        LocalControlRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(socketPath);
        ArgumentNullException.ThrowIfNull(request);
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("The local control socket is only available on Linux.");
        }

        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), cancellationToken).ConfigureAwait(false);
        if (!LinuxLocalSecurity.TryGetPeerUserId(socket, out var uid) || uid != 0)
        {
            throw new IOException("The local control socket peer is not the root daemon.");
        }

        await using var stream = new NetworkStream(socket, ownsSocket: false);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        using var reader = new StreamReader(stream, new UTF8Encoding(false), leaveOpen: true);

        var requestType = LocalControlJsonContext.Default.GetTypeInfo(typeof(LocalControlRequest))
                          as System.Text.Json.Serialization.Metadata.JsonTypeInfo<LocalControlRequest>
                          ?? throw new InvalidOperationException("Local control JSON type info is missing.");
        await writer.WriteLineAsync(JsonSerializer.Serialize(request, requestType).AsMemory(), cancellationToken)
            .ConfigureAwait(false);
        var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)
                   ?? throw new IOException("The control socket closed without a response.");
        var responseType = LocalControlJsonContext.Default.GetTypeInfo(typeof(LocalControlResponse))
                           as System.Text.Json.Serialization.Metadata.JsonTypeInfo<LocalControlResponse>
                           ?? throw new InvalidOperationException("Local control JSON type info is missing.");
        return JsonSerializer.Deserialize(line, responseType)
               ?? throw new IOException("Unable to parse the control socket response.");
    }
}
