using System.Net.Sockets;
using System.Text;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>Runs a controllable Unix socket peer for BIRD protocol tests.</summary>
internal sealed class BirdTestSocket : IDisposable
{
    /// <summary>Directory containing the temporary socket endpoint.</summary>
    private readonly DirectoryInfo _root;

    /// <summary>Listener accepting independent BIRD sessions.</summary>
    private readonly Socket _listener;

    /// <summary>Creates a short, isolated socket path and starts listening.</summary>
    /// <exception cref="SocketException">The Unix socket cannot be opened.</exception>
    public BirdTestSocket()
    {
        _root = Directory.CreateTempSubdirectory("bg-");
        Path = System.IO.Path.Combine(_root.FullName, "b");
        _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        _listener.Bind(new UnixDomainSocketEndPoint(Path));
        _listener.Listen();
    }

    /// <summary>Gets the local socket path.</summary>
    public string Path { get; }

    /// <summary>Gets whether another connection has been opened but not accepted.</summary>
    public bool HasPendingConnection => _listener.Poll(0, SelectMode.SelectRead);

    /// <summary>Accepts an incoming CLI session.</summary>
    /// <param name="cancellationToken">Cancellation of the test.</param>
    /// <returns>The connected peer.</returns>
    /// <exception cref="OperationCanceledException">The test was canceled.</exception>
    public async Task<Connection> AcceptAsync(CancellationToken cancellationToken)
    {
        return new Connection(await _listener.AcceptAsync(cancellationToken));
    }

    /// <summary>Closes the listener and removes the owned test directory.</summary>
    public void Dispose()
    {
        _listener.Dispose();
        _root.Delete(recursive: true);
    }

    /// <summary>Acts as the BIRD side of one connected session.</summary>
    internal sealed class Connection : IDisposable
    {
        /// <summary>The accepted socket.</summary>
        private readonly Socket _socket;

        /// <summary>Socket stream for CLI responses.</summary>
        private readonly NetworkStream _wire;

        /// <summary>Reads command lines from the daemon.</summary>
        private readonly StreamReader _commands;

        /// <summary>Wraps the accepted socket.</summary>
        /// <param name="socket">The socket owned by the fixture connection.</param>
        public Connection(Socket socket)
        {
            _socket = socket;
            _wire = new NetworkStream(socket, ownsSocket: true);
            _commands = new StreamReader(_wire);
        }

        /// <summary>Gets whether the session has unread input or was closed by the client.</summary>
        public bool HasInput => _socket.Poll(0, SelectMode.SelectRead);

        /// <summary>Writes a wire fragment to the control session.</summary>
        /// <param name="text">The text to send, including any newline delimiters.</param>
        /// <param name="cancellationToken">Cancellation of the test.</param>
        /// <returns>A task that completes after the fragment is written.</returns>
        /// <exception cref="IOException">The client disconnected before the fragment was written.</exception>
        /// <exception cref="OperationCanceledException">The test was canceled.</exception>
        public ValueTask SendAsync(string text, CancellationToken cancellationToken)
        {
            return _wire.WriteAsync(Encoding.UTF8.GetBytes(text), cancellationToken);
        }

        /// <summary>Reads the next CLI command from the daemon.</summary>
        /// <param name="cancellationToken">Cancellation of the test.</param>
        /// <returns>The command, or null when the daemon closed the session.</returns>
        /// <exception cref="IOException">The socket failed while reading.</exception>
        /// <exception cref="OperationCanceledException">The test was canceled.</exception>
        public ValueTask<string?> ReadAsync(CancellationToken cancellationToken)
        {
            return _commands.ReadLineAsync(cancellationToken);
        }

        /// <summary>Closes the test session.</summary>
        public void Dispose()
        {
            _commands.Dispose();
            _wire.Dispose();
        }
    }
}
