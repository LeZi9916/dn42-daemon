using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for connection view model.
    /// </summary>
    public sealed class ConnectionViewModelTests
    {
        /// <summary>
        /// Connect with ssh identity updates state and clears passphrase.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ConnectWithSshIdentityUpdatesStateAndClearsPassphrase()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.ConnectionViewModel;
            var fake = session.Connection;
            await fake.DisconnectAsync();
            var keyPath = WriteDummyKey(session);
            ConfigureSsh(viewModel, keyPath);
            viewModel.Passphrase = "one-time-passphrase";

            await viewModel.ConnectCommand.ExecuteAsync(null);

            Assert.False(viewModel.HasError);
            Assert.True(viewModel.IsConnected);
            Assert.Equal("已连接", viewModel.ConnectionStateText);
            Assert.Equal("cn1", viewModel.ConnectedNodeName);
            Assert.Equal(1, fake.ConnectCount);
            Assert.NotNull(fake.ActiveProfile);
            Assert.Equal("cn1", fake.ActiveProfile!.NodeName);
            Assert.Equal(AuthenticationMethod.Ssh, fake.ActiveProfile.AuthenticationMethod);
            Assert.Equal(string.Empty, viewModel.Passphrase);
            Assert.Contains("已连接 cn1", viewModel.StatusText, StringComparison.Ordinal);
        }

        /// <summary>
        /// Fingerprint mismatch shows actionable chinese error.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task FingerprintMismatchShowsActionableChineseError()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.ConnectionViewModel;
            var fake = session.Connection;
            await fake.DisconnectAsync();
            var keyPath = WriteDummyKey(session);
            ConfigureSsh(viewModel, keyPath);
            viewModel.Passphrase = "one-time-passphrase";
            fake.Failure = new DaemonClientException("fingerprint_mismatch", "mismatch");

            await viewModel.ConnectCommand.ExecuteAsync(null);

            Assert.True(viewModel.HasError);
            Assert.Equal(ConnectionErrors.FingerprintMismatch, viewModel.ErrorText);
            Assert.False(viewModel.IsConnected);
            Assert.Equal(string.Empty, viewModel.Passphrase);
            Assert.Equal("连接失败。", viewModel.StatusText);
        }

        /// <summary>
        /// Test connection does not keep session.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task TestConnectionDoesNotKeepSession()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.ConnectionViewModel;
            var fake = session.Connection;
            await fake.DisconnectAsync();
            var keyPath = WriteDummyKey(session);
            ConfigureSsh(viewModel, keyPath);

            await viewModel.TestConnectionCommand.ExecuteAsync(null);

            Assert.False(viewModel.HasError);
            Assert.False(viewModel.IsConnected);
            Assert.Equal(1, fake.TestCount);
            Assert.Contains("连接测试通过", viewModel.StatusText, StringComparison.Ordinal);
        }

        /// <summary>
        /// Trust failure maps to actionable text.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task TrustFailureMapsToActionableText()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.ConnectionViewModel;
            var fake = session.Connection;
            await fake.DisconnectAsync();
            var keyPath = WriteDummyKey(session);
            ConfigureSsh(viewModel, keyPath);
            fake.Failure = new DaemonClientException("server_signature_invalid", "bad signature");

            await viewModel.TestConnectionCommand.ExecuteAsync(null);

            Assert.True(viewModel.HasError);
            Assert.Equal(ConnectionErrors.TrustFailure, viewModel.ErrorText);
            Assert.Contains("中间人", viewModel.ErrorText, StringComparison.Ordinal);
        }

        /// <summary>
        /// Try create profile validates required fields.
        /// </summary>
        [Fact]
        public void TryCreateProfileValidatesRequiredFields()
        {
            using var session = new FrontendTestSession();
            var viewModel = session.ConnectionViewModel;
            viewModel.NodeName = string.Empty;

            Assert.False(viewModel.TryCreateProfile(out _));
            Assert.True(viewModel.HasError);

            viewModel.NodeName = "cn1";
            viewModel.PinnedFingerprint = string.Empty;
            Assert.False(viewModel.TryCreateProfile(out _));
            Assert.Contains("固定 PGP 指纹", viewModel.ErrorText, StringComparison.Ordinal);

            viewModel.PinnedFingerprint = "0123456789ABCDEF0123456789ABCDEF01234567";
            viewModel.SelectedAuthMethod = AuthMethodOption.Find(AuthenticationMethod.Ssh);
            viewModel.SshPrincipal = "lezi@dn42";
            viewModel.SshPrivateKeyPath = Path.Combine(session.ProjectRoot, "missing-key");
            Assert.False(viewModel.TryCreateProfile(out _));
            Assert.Contains("SSH 私钥文件不存在", viewModel.ErrorText, StringComparison.Ordinal);
        }

        /// <summary>
        /// Performs write dummy key.
        /// </summary>
        /// <param name="session">The session.</param>
        /// <returns>The resulting string.</returns>
        private static string WriteDummyKey(FrontendTestSession session)
        {
            var path = Path.Combine(session.ProjectRoot, "ssh-key-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(path, "dummy");
            return path;
        }

        /// <summary>
        /// Performs configure ssh.
        /// </summary>
        /// <param name="viewModel">The view model.</param>
        /// <param name="keyPath">The key path.</param>
        private static void ConfigureSsh(ConnectionViewModel viewModel, string keyPath)
        {
            viewModel.NodeName = "cn1";
            viewModel.SelectedAuthMethod = AuthMethodOption.Find(AuthenticationMethod.Ssh);
            viewModel.SshPrincipal = "lezi@dn42";
            viewModel.SshPrivateKeyPath = keyPath;
            viewModel.PinnedFingerprint = "0123456789ABCDEF0123456789ABCDEF01234567";
        }
    }
}
