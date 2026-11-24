using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace Dn42Daemon.Daemon.LocalControl
{
    public static class LocalControlClient
    {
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
}
