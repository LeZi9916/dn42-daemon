using Renci.SshNet;
using Renci.SshNet.Common;

namespace Dn42Daemon.Client;

/// <summary>Provides a duplex stream over the binary stdin and stdout of one SSH exec command.</summary>
internal sealed class SshCommandStream : Stream
{
    /// <summary>The SSH command that owns all three streams.</summary>
    private readonly SshCommand _command;

    /// <summary>The command stream used for writes.</summary>
    private readonly Stream _stdin;

    /// <summary>The command stream used for reads.</summary>
    private readonly Stream _stdout;

    /// <summary>The diagnostic stream drained separately from the HTTP bytes.</summary>
    private readonly Stream _stderr;

    /// <summary>Returns the connection's admission slot after all of the command streams are closed.</summary>
    private readonly Action _releaseChannel;

    /// <summary>Tracks whether the channel and streams have been released.</summary>
    private int _disposed;

    /// <summary>Initializes a duplex stream for a started SSH command.</summary>
    /// <param name="command">The executing command whose lifetime this stream owns.</param>
    /// <param name="completion">The task reporting completion of the command.</param>
    /// <param name="releaseChannel">Returns the channel's connection admission slot.</param>
    /// <param name="cancellationToken">The token that cancels opening the command stream.</param>
    /// <exception cref="OperationCanceledException">The connection was canceled while opening.</exception>
    /// <exception cref="InvalidOperationException">The command exited before its input stream became available.</exception>
    public SshCommandStream(
        SshCommand command,
        Task completion,
        Action releaseChannel,
        CancellationToken cancellationToken)
    {
        _ = ObserveCompletionAsync(completion);
        cancellationToken.ThrowIfCancellationRequested();
        _command = command;
        _stdin = command.CreateInputStream();
        _stdout = command.OutputStream;
        _stderr = command.ExtendedOutputStream;
        _releaseChannel = releaseChannel;
        _ = DrainStderrAsync();
    }

    /// <inheritdoc/>
    public override bool CanRead
    {
        get
        {
            return Volatile.Read(ref _disposed) == 0;
        }
    }

    /// <inheritdoc/>
    public override bool CanSeek
    {
        get
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public override bool CanWrite
    {
        get
        {
            return Volatile.Read(ref _disposed) == 0;
        }
    }

    /// <inheritdoc/>
    public override long Length
    {
        get
        {
            throw new NotSupportedException();
        }
    }

    /// <inheritdoc/>
    public override long Position
    {
        get
        {
            throw new NotSupportedException();
        }
        set
        {
            throw new NotSupportedException();
        }
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
    {
        return _stdout.Read(buffer, offset, count);
    }

    /// <inheritdoc/>
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <inheritdoc/>
    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        using var cancel = RegisterAbort(cancellationToken);
        var count = await _stdout.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return count;
    }

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
    {
        _stdin.Write(buffer, offset, count);
    }

    /// <inheritdoc/>
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <inheritdoc/>
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        using var cancel = RegisterAbort(cancellationToken);
        await _stdin.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <inheritdoc/>
    public override void Flush()
    {
        _stdin.Flush();
    }

    /// <inheritdoc/>
    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        return _stdin.FlushAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            try
            {
                _command.Dispose();
            }
            catch (Exception exception) when (exception is SshException or IOException or ObjectDisposedException)
            {
                // The transport can already be unavailable when the channel is being closed.
            }
            finally
            {
                _stdout.Dispose();
                _stderr.Dispose();
                _releaseChannel();
            }
        }

        base.Dispose(disposing);
    }

    /// <summary>Closes the whole channel to release any blocking SSH.NET pipe readers on cancellation.</summary>
    /// <param name="cancellationToken">The token for the current stream operation.</param>
    /// <returns>A registration owned by the stream operation.</returns>
    /// <exception cref="OperationCanceledException">The stream operation was already canceled.</exception>
    private CancellationTokenRegistration RegisterAbort(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return cancellationToken.UnsafeRegister(static stream => ((SshCommandStream)stream!).Dispose(), this);
    }

    /// <summary>Consumes diagnostic output up to the SSH ingress limit without logging remote content.</summary>
    /// <returns>The diagnostic drain task.</returns>
    private async Task DrainStderrAsync()
    {
        var buffer = new byte[4096];
        try
        {
            while (true)
            {
                var read = await _stderr.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
                if (read == 0)
                {
                    return;
                }

            }
        }
        catch (Exception exception) when (exception is SshException or IOException or ObjectDisposedException)
        {
            Dispose();
        }
    }

    /// <summary>Observes command completion independently of HTTP response processing.</summary>
    /// <param name="completion">The executing SSH command task.</param>
    /// <returns>A task that finishes after SSH command cleanup.</returns>
    private static async Task ObserveCompletionAsync(Task completion)
    {
        await completion.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }
}
