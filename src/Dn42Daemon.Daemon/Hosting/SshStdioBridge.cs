using Dn42Daemon.Contracts.Protocol;
using System.Net.Sockets;

namespace Dn42Daemon.Daemon.Hosting;

/// <summary>
/// Connects an approved OpenSSH exec channel to the node's fixed application socket.
/// </summary>
public static class SshStdioBridge
{
    /// <summary>
    /// Verifies the fixed command supplied to the OpenSSH forced command.
    /// </summary>
    /// <param name="command">The value supplied by sshd in SSH_ORIGINAL_COMMAND.</param>
    /// <returns>Whether the request selects the daemon API.</returns>
    public static bool IsExpectedCommand(string? command)
    {
        return string.Equals(command, SshApiProtocol.RemoteCommand, StringComparison.Ordinal);
    }

    /// <summary>
    /// Relays bytes between SSH standard streams and the daemon API socket.
    /// </summary>
    /// <param name="input">The SSH channel's input stream.</param>
    /// <param name="output">The SSH channel's output stream.</param>
    /// <param name="cancellationToken">Cancels the connection and stream relay.</param>
    /// <returns>A task that completes after the application socket closes.</returns>
    /// <exception cref="PlatformNotSupportedException">The host is not Linux.</exception>
    /// <exception cref="SocketException">The local socket connection failed.</exception>
    /// <exception cref="IOException">The local socket is not owned by the root daemon, or the relay fails.</exception>
    /// <exception cref="OperationCanceledException">The relay is canceled.</exception>
    public static async Task RunAsync(Stream input, Stream output, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("The SSH bridge requires Linux.");
        }

        using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        await socket.ConnectAsync(new UnixDomainSocketEndPoint(SshApiSocket.Path), cancellationToken).ConfigureAwait(false);
        if (!LinuxLocalSecurity.TryGetPeerUserId(socket, out var uid) || uid != 0)
        {
            throw new IOException("The local API socket peer is not the root daemon.");
        }

        await using var transport = new NetworkStream(socket, ownsSocket: false);
        using var relayCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // Keep the Unix socket open for the response when SSH stdin reaches EOF.
        // Kestrel treats an input half-close as a disconnected HTTP client.
        var send = input.CopyToAsync(transport, relayCancellation.Token);
        var receive = transport.CopyToAsync(output, relayCancellation.Token);
        try
        {
            if (await Task.WhenAny(send, receive).ConfigureAwait(false) == send)
            {
                await send.ConfigureAwait(false);
            }

            await receive.ConfigureAwait(false);
            await output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await relayCancellation.CancelAsync().ConfigureAwait(false);
            if (!send.IsCompletedSuccessfully)
            {
                // Closed SSH stdin may still have a pending console read when the socket finishes first.
                _ = send.ContinueWith(
                    static task => _ = task.Exception,
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }
    }
}
