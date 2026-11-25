using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Dn42Daemon.Client
{
    /// <summary>
    /// Manages a local SSH port forward that tunnels HTTP traffic to a remote dn42 daemon.
    /// </summary>
    public sealed class SshTunnel : IAsyncDisposable
    {
        /// <summary>
        /// The ssh process that owns the port forward.
        /// </summary>
        private readonly Process _process;
        /// <summary>
        /// Accumulates standard error output from the ssh process.
        /// </summary>
        private readonly StringBuilder _stderr = new();
        /// <summary>
        /// The background task that drains standard error into <see cref="_stderr"/>.
        /// </summary>
        private readonly Task _stderrTask;
        /// <summary>
        /// Tracks whether <see cref="DisposeAsync"/> has already run.
        /// </summary>
        private bool _disposed;

        /// <summary>
        /// Initializes a new instance of the <see cref="SshTunnel"/> class for an already-started ssh process.
        /// </summary>
        /// <param name="process">The running ssh process that owns the port forward.</param>
        /// <param name="localPort">The local loopback port that forwards to the remote daemon.</param>
        private SshTunnel(Process process, int localPort)
        {
            _process = process;
            LocalPort = localPort;
            LocalBaseAddress = new Uri($"http://127.0.0.1:{localPort}");
            _stderrTask = ReadStandardErrorAsync(process.StandardError, _stderr);
        }

        /// <summary>
        /// Gets the local loopback port that forwards to the remote daemon port.
        /// </summary>
        public int LocalPort { get; }

        /// <summary>
        /// Gets the base HTTP address pointing at the local end of the tunnel.
        /// </summary>
        public Uri LocalBaseAddress { get; }

        /// <summary>
        /// Gets the standard error text produced by the ssh process, capped at 8192 characters.
        /// </summary>
        public string ErrorOutput
        {
            get
            {
                lock (_stderr)
                {
                    return _stderr.ToString();
                }
            }
        }

        /// <summary>
        /// Starts an ssh process and waits until the local forwarded port accepts connections.
        /// </summary>
        /// <param name="host">The SSH host to connect to.</param>
        /// <param name="user">The SSH user to connect as.</param>
        /// <param name="sshPort">The SSH server port on the remote host.</param>
        /// <param name="remotePort">The daemon port on the remote host to forward to.</param>
        /// <param name="identityFile">An optional path to the SSH private key used for authentication.</param>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that resolves to a ready tunnel.</returns>
        /// <exception cref="ArgumentException">Thrown when <paramref name="host"/> or <paramref name="user"/> is null or whitespace.</exception>
        /// <exception cref="DaemonClientException">Thrown when ssh cannot be started or the tunnel fails to become ready.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        public static async Task<SshTunnel> StartAsync(
            string host,
            string user,
            int sshPort,
            int remotePort,
            string? identityFile,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(host);
            ArgumentException.ThrowIfNullOrWhiteSpace(user);

            var localPort = GetFreeLoopbackPort();
            var startInfo = new ProcessStartInfo
            {
                FileName = OperatingSystem.IsWindows() ? "ssh.exe" : "ssh",
                RedirectStandardError = true,
                RedirectStandardOutput = false,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-N");
            startInfo.ArgumentList.Add("-T");
            startInfo.ArgumentList.Add("-o");
            startInfo.ArgumentList.Add("BatchMode=yes");
            startInfo.ArgumentList.Add("-o");
            startInfo.ArgumentList.Add("ExitOnForwardFailure=yes");
            startInfo.ArgumentList.Add("-o");
            startInfo.ArgumentList.Add("ServerAliveInterval=15");
            startInfo.ArgumentList.Add("-o");
            startInfo.ArgumentList.Add("ServerAliveCountMax=3");
            startInfo.ArgumentList.Add("-L");
            startInfo.ArgumentList.Add($"127.0.0.1:{localPort}:127.0.0.1:{remotePort}");
            startInfo.ArgumentList.Add("-p");
            startInfo.ArgumentList.Add(sshPort.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (!string.IsNullOrWhiteSpace(identityFile))
            {
                startInfo.ArgumentList.Add("-i");
                startInfo.ArgumentList.Add(identityFile);
            }

            startInfo.ArgumentList.Add($"{user}@{host}");

            var process = new Process { StartInfo = startInfo };
            try
            {
                if (!process.Start())
                {
                    throw new DaemonClientException("ssh_tunnel_failed", "Unable to start ssh.");
                }
            }
            catch (Win32Exception exception)
            {
                process.Dispose();
                throw new DaemonClientException("ssh_unavailable", "The OpenSSH client is not available.", exception);
            }

            var tunnel = new SshTunnel(process, localPort);
            try
            {
                await tunnel.WaitForPortAsync(cancellationToken).ConfigureAwait(false);
                return tunnel;
            }
            catch
            {
                await tunnel.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// Stops the ssh process and releases all resources held by the tunnel.
        /// </summary>
        /// <returns>A value task that completes when cleanup is finished.</returns>
        public async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                }

                await _process.WaitForExitAsync().ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
            }
            catch (Win32Exception)
            {
            }
            finally
            {
                _process.Dispose();
                try
                {
                    await _stderrTask.ConfigureAwait(false);
                }
                catch (IOException)
                {
                }
            }
        }

        /// <summary>
        /// Polls the local forwarded port until it accepts a connection or a timeout elapses.
        /// </summary>
        /// <param name="cancellationToken">A token used to cancel the operation.</param>
        /// <returns>A task that completes once the tunnel is accepting connections.</returns>
        /// <exception cref="DaemonClientException">Thrown when ssh exits early or the tunnel is not ready within 15 seconds.</exception>
        /// <exception cref="OperationCanceledException">Thrown when <paramref name="cancellationToken"/> is canceled.</exception>
        private async Task WaitForPortAsync(CancellationToken cancellationToken)
        {
            var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(15);
            while (DateTimeOffset.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_process.HasExited)
                {
                    throw new DaemonClientException(
                        "ssh_tunnel_failed",
                        "ssh exited before the tunnel was ready: " + ErrorOutput.Trim());
                }

                try
                {
                    using var client = new TcpClient();
                    await client.ConnectAsync(IPAddress.Loopback, LocalPort, cancellationToken).ConfigureAwait(false);
                    return;
                }
                catch (SocketException)
                {
                }

                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            }

            throw new DaemonClientException("ssh_tunnel_timeout", "Timed out waiting for the SSH tunnel.");
        }

        /// <summary>
        /// Continuously reads standard error from the ssh process into a bounded buffer.
        /// </summary>
        /// <param name="reader">The reader attached to the ssh process standard error stream.</param>
        /// <param name="target">The buffer that receives the captured text.</param>
        /// <returns>A task that completes when the standard error stream is closed.</returns>
        /// <exception cref="IOException">Thrown when the standard error stream cannot be read.</exception>
        private static async Task ReadStandardErrorAsync(StreamReader reader, StringBuilder target)
        {
            var buffer = new char[1024];
            while (true)
            {
                var read = await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false);
                if (read == 0)
                {
                    return;
                }

                lock (target)
                {
                    if (target.Length < 8192)
                    {
                        target.Append(buffer, 0, read);
                    }
                }
            }
        }

        /// <summary>
        /// Reserves an available TCP port on the loopback interface by binding to port zero.
        /// </summary>
        /// <returns>The number of a currently free loopback port.</returns>
        /// <exception cref="SocketException">Thrown when no loopback port can be bound.</exception>
        private static int GetFreeLoopbackPort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }
    }
}
