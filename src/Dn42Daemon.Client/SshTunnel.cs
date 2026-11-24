using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Dn42Daemon.Client
{
    public sealed class SshTunnel : IAsyncDisposable
    {
        private readonly Process _process;
        private readonly StringBuilder _stderr = new();
        private readonly Task _stderrTask;
        private bool _disposed;

        private SshTunnel(Process process, int localPort)
        {
            _process = process;
            LocalPort = localPort;
            LocalBaseAddress = new Uri($"http://127.0.0.1:{localPort}");
            _stderrTask = ReadStandardErrorAsync(process.StandardError, _stderr);
        }

        public int LocalPort { get; }

        public Uri LocalBaseAddress { get; }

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
