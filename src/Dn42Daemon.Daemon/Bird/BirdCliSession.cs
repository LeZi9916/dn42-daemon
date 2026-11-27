using Dn42Daemon.Core.Bird;
using System.Buffers;
using System.Globalization;
using System.Net.Sockets;
using System.Text;

namespace Dn42Daemon.Daemon.Bird;

/// <summary>One restricted BIRD control session, owned by a single serial caller.</summary>
internal sealed class BirdCliSession : IDisposable
{
    /// <summary>Maximum bytes consumed for one CLI reply, including its framing.</summary>
    private const int ReplyBudget = 1024 * 1024;

    /// <summary>Strict UTF-8 decoder for CLI payloads.</summary>
    private static readonly UTF8Encoding s_utf8 = new(false, true);

    /// <summary>Control socket selected by local configuration.</summary>
    private readonly UnixDomainSocketEndPoint _endpoint;

    /// <summary>Buffer containing bytes already read from the socket.</summary>
    private readonly byte[] _receiveBuffer = new byte[8192];

    /// <summary>First unread byte in the receive buffer.</summary>
    private int _offset;

    /// <summary>End of the bytes available in the receive buffer.</summary>
    private int _end;

    /// <summary>Connected stream, which owns the socket.</summary>
    private NetworkStream? _stream;

    /// <summary>Initializes a session that connects on demand.</summary>
    /// <param name="socketPath">Absolute filesystem path to BIRD's Unix socket.</param>
    /// <exception cref="ArgumentException">The socket path is invalid.</exception>
    public BirdCliSession(string socketPath)
    {
        _endpoint = new UnixDomainSocketEndPoint(socketPath);
    }

    /// <summary>Executes one CLI command and leaves the connection positioned at the next reply.</summary>
    /// <param name="command">Trusted command assembled from fixed verbs and validated arguments.</param>
    /// <param name="cancellationToken">Lifetime and deadline of the command or its batch.</param>
    /// <param name="routeLimit">Maximum complete route records to read, or null for a non-route command.</param>
    /// <returns>The terminal code and complete payload lines, or a bounded partial reply.</returns>
    /// <exception cref="BirdCommandException">The socket or protocol is unavailable.</exception>
    /// <exception cref="OperationCanceledException">The command deadline elapsed or the operation was canceled.</exception>
    public async Task<BirdCliReply> QueryAsync(string command, CancellationToken cancellationToken, int? routeLimit = null)
    {
        try
        {
            if (_stream is null)
            {
                await ConnectAsync(cancellationToken).ConfigureAwait(false);
            }

            var reply = await SendAsync(command, routeLimit, cancellationToken).ConfigureAwait(false);
            if (reply.Truncated)
            {
                Dispose();
            }

            return reply;
        }
        catch (OperationCanceledException)
        {
            Dispose();
            throw;
        }
        catch (BirdCommandException)
        {
            Dispose();
            throw;
        }
        catch (Exception exception) when (exception is IOException or SocketException or DecoderFallbackException)
        {
            Dispose();
            throw new BirdCommandException("The BIRD control session is unavailable or returned an invalid reply.");
        }
    }

    /// <summary>Connects and completes the welcome and restriction handshakes.</summary>
    /// <param name="cancellationToken">The operation deadline.</param>
    /// <returns>A task that completes once read-only access is confirmed.</returns>
    /// <exception cref="SocketException">The control socket cannot be reached.</exception>
    /// <exception cref="BirdCommandException">BIRD did not complete the restriction handshake.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
    private async Task ConnectAsync(CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(_endpoint, cancellationToken).ConfigureAwait(false);
            _stream = new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }

        var greeting = await ReadReplyAsync(null, cancellationToken).ConfigureAwait(false);
        if (greeting.Code != 1 || greeting.Truncated)
        {
            throw new BirdCommandException("BIRD did not send a valid welcome reply.");
        }

        var restricted = await SendAsync("restrict", null, cancellationToken).ConfigureAwait(false);
        if (restricted.Code != 16 || restricted.Truncated)
        {
            throw new BirdCommandException("BIRD did not confirm restricted access.");
        }
    }

    /// <summary>Writes a newline-terminated command and reads its reply.</summary>
    /// <param name="command">The trusted CLI command.</param>
    /// <param name="routeLimit">Optional maximum number of route records.</param>
    /// <param name="cancellationToken">The operation deadline.</param>
    /// <returns>The framed reply.</returns>
    /// <exception cref="IOException">The socket was closed or a write failed.</exception>
    /// <exception cref="BirdCommandException">BIRD returned invalid framing.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
    private async Task<BirdCliReply> SendAsync(string command, int? routeLimit, CancellationToken cancellationToken)
    {
        await _stream!.WriteAsync(s_utf8.GetBytes(command + "\n"), cancellationToken).ConfigureAwait(false);
        return await ReadReplyAsync(routeLimit, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads framed payload lines through the terminal code or the response budget.</summary>
    /// <param name="routeLimit">Optional maximum number of route records.</param>
    /// <param name="cancellationToken">The operation deadline.</param>
    /// <returns>The framed reply with only complete records when truncated.</returns>
    /// <exception cref="IOException">The socket closed before the terminal code.</exception>
    /// <exception cref="BirdCommandException">BIRD returned invalid framing.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
    private async Task<BirdCliReply> ReadReplyAsync(int? routeLimit, CancellationToken cancellationToken)
    {
        var buffer = new ArrayBufferWriter<byte>();
        var lines = new List<BirdCliLine>();
        var remaining = ReplyBudget;
        var previousCode = -1;
        var routes = 0;
        var lastRoute = -1;
        while (await ReadLineAsync(buffer, remaining, cancellationToken).ConfigureAwait(false))
        {
            remaining -= buffer.WrittenCount;
            var payload = buffer.WrittenSpan[..^1];
            if (!payload.IsEmpty && payload[^1] == '\r')
            {
                payload = payload[..^1];
            }

            var line = s_utf8.GetString(payload);
            buffer.Clear();

            if (line.StartsWith('+'))
            {
                continue;
            }

            if (line.StartsWith(' ') && previousCode >= 0)
            {
                lines.Add(new BirdCliLine(previousCode, line[1..]));
            }
            else
            {
                if (line.Length < 5 || line[4] is not ('-' or ' ') ||
                    !int.TryParse(line.AsSpan(0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out previousCode))
                {
                    throw new BirdCommandException("BIRD returned an invalid control reply.");
                }

                if (line[4] == ' ')
                {
                    return new BirdCliReply(previousCode, lines, line[5..], Truncated: false);
                }

                if (previousCode == 8000)
                {
                    throw new BirdCommandException("BIRD could not generate a complete control reply.");
                }

                lines.Add(new BirdCliLine(previousCode, line[5..]));
            }

            if (routeLimit.HasValue && lines[^1].IsRouteStart)
            {
                if (routes == routeLimit.Value)
                {
                    lines.RemoveAt(lines.Count - 1);
                    return new BirdCliReply(0, lines, string.Empty, Truncated: true);
                }

                routes++;
                lastRoute = lines.Count - 1;
            }
        }

        // Without a terminator or another route header, the final route may be incomplete.
        if (lastRoute >= 0)
        {
            lines.RemoveRange(lastRoute, lines.Count - lastRoute);
        }

        return new BirdCliReply(0, lines, string.Empty, Truncated: true);
    }

    /// <summary>Reads a full wire line without buffering more than the remaining reply budget.</summary>
    /// <param name="line">Reusable buffer for the current line.</param>
    /// <param name="remaining">Remaining byte budget including the newline.</param>
    /// <param name="cancellationToken">The operation deadline.</param>
    /// <returns>Whether a complete line fit in the budget.</returns>
    /// <exception cref="IOException">The peer closed the connection before the reply ended.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled.</exception>
    private async ValueTask<bool> ReadLineAsync(
        ArrayBufferWriter<byte> line, int remaining, CancellationToken cancellationToken)
    {
        while (line.WrittenCount < remaining)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_offset == _end)
            {
                _end = await _stream!.ReadAsync(_receiveBuffer, cancellationToken).ConfigureAwait(false);
                _offset = 0;
                if (_end == 0)
                {
                    throw new IOException("BIRD closed its control session.");
                }
            }

            var available = _receiveBuffer.AsSpan(_offset, Math.Min(_end - _offset, remaining - line.WrittenCount));
            var newline = available.IndexOf((byte)'\n');
            var count = newline < 0 ? available.Length : newline + 1;
            line.Write(available[..count]);
            _offset += count;
            if (newline >= 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Closes the current connection and discards any unread reply bytes.</summary>
    public void Dispose()
    {
        _stream?.Dispose();
        _stream = null;
        _offset = 0;
        _end = 0;
    }
}

/// <summary>A payload line with an explicit or inherited BIRD response code.</summary>
/// <param name="Code">BIRD's numeric line type.</param>
/// <param name="Text">Text after the wire prefix, retaining its indentation.</param>
internal readonly record struct BirdCliLine(int Code, string Text)
{
    /// <summary>Gets whether the line starts a route record, including alternate paths.</summary>
    public bool IsRouteStart =>
        Code == 1007 && !Text.StartsWith('\t') && Text.Contains(" [", StringComparison.Ordinal);
}

/// <summary>A framed response from BIRD's control socket.</summary>
/// <param name="Code">Terminal status code, or zero when the read was intentionally truncated.</param>
/// <param name="Lines">The complete payload lines retained by the reader.</param>
/// <param name="Message">The terminal status text.</param>
/// <param name="Truncated">Whether any of the reply was left unread.</param>
internal sealed record BirdCliReply(int Code, List<BirdCliLine> Lines, string Message, bool Truncated);
