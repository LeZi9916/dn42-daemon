using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for security view model.
    /// </summary>
    public sealed class SecurityViewModelTests
    {
        /// <summary>
        /// Refresh shows identity and matches pinned fingerprint.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RefreshShowsIdentityAndMatchesPinnedFingerprint()
        {
            using var session = new FrontendTestSession();
            var security = session.Security;

            await security.RefreshCommand.ExecuteAsync(null);

            Assert.False(security.HasError);
            Assert.True(security.HasIdentity);
            Assert.Equal("cn1", security.NodeNameText);
            Assert.Equal("0.1.0-test", security.DaemonVersionText);
            Assert.Equal("v1", security.ApiVersionText);
            Assert.Equal("1", security.ProtocolVersionText);
            Assert.True(security.FingerprintMatches);
            Assert.Equal("指纹一致", security.FingerprintStatusText);
            Assert.False(security.ProtocolMismatch);
        }

        /// <summary>
        /// Disconnected session clears identity and disables commands.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DisconnectedSessionClearsIdentityAndDisablesCommands()
        {
            using var session = new FrontendTestSession();
            var security = session.Security;
            await session.Connection.DisconnectAsync();

            Assert.False(security.IsConnected);
            Assert.False(security.RefreshCommand.CanExecute(null));
            Assert.False(security.HasIdentity);
            await security.RefreshCommand.ExecuteAsync(null);

            Assert.False(security.HasDiagnostics);
        }

        /// <summary>
        /// Add trust entry submits the form and refreshes.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task AddTrustEntrySubmitsTheFormAndRefreshes()
        {
            using var session = new FrontendTestSession();
            var security = session.Security;
            var fake = session.Connection;
            fake.TrustEntries.Add(new TrustEntry
            {
                Name = "existing",
                Method = AuthenticationMethod.OpenPgp,
                Identity = "pgp:AAAA",
                Role = TrustRole.Admin,
                Fingerprint = "AAAA",
                AddedAt = DateTimeOffset.UtcNow
            });

            await security.RefreshCommand.ExecuteAsync(null);
            Assert.True(security.HasTrustEntries);
            Assert.Single(security.TrustEntries);
            Assert.Contains("管理员 1", security.TrustSummary, StringComparison.Ordinal);

            security.TrustName = "dev";
            security.TrustKeyContent = "-----BEGIN PGP PUBLIC KEY BLOCK-----";
            Assert.True(security.AddTrustCommand.CanExecute(null));

            session.Dialogs.ConfirmResult = true;
            await security.AddTrustCommand.ExecuteAsync(null);

            Assert.False(security.HasError);
            Assert.Equal(1, fake.TrustMutationCount);
            var request = Assert.IsType<TrustAddRequest>(fake.LastTrustRequest);
            Assert.Equal("pgp", request.Method);
            Assert.Equal("dev", request.Name);
            Assert.Equal("admin", request.Role);
            Assert.Equal(string.Empty, security.TrustName);
        }

        /// <summary>
        /// Add trust failure is surfaced.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task AddTrustFailureIsSurfaced()
        {
            using var session = new FrontendTestSession();
            var security = session.Security;
            session.Connection.TrustMutation = new TrustMutationResponse
            {
                Success = false,
                Failure = "invalid_public_key"
            };
            security.TrustName = "dev";
            security.TrustKeyContent = "not-a-key";
            session.Dialogs.ConfirmResult = true;

            await security.AddTrustCommand.ExecuteAsync(null);

            Assert.True(security.HasError);
            Assert.Contains("公钥无法解析", security.ErrorText, StringComparison.Ordinal);
        }

        /// <summary>
        /// Remove trust uses the selected entry method.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RemoveTrustUsesTheSelectedEntryMethod()
        {
            using var session = new FrontendTestSession();
            var security = session.Security;
            var fake = session.Connection;
            fake.TrustEntries.Add(new TrustEntry
            {
                Name = "dev",
                Method = AuthenticationMethod.Ssh,
                Identity = "ssh:dev@dn42",
                Role = TrustRole.ReadOnly,
                Fingerprint = "SHA256:AAAA",
                AddedAt = DateTimeOffset.UtcNow
            });

            await security.RefreshCommand.ExecuteAsync(null);
            security.SelectedTrustEntry = security.TrustEntries[0];
            session.Dialogs.ConfirmResult = true;
            await security.RemoveTrustCommand.ExecuteAsync(null);

            Assert.Equal("ssh:dev@dn42", fake.LastRemovedTrustIdentity);
            Assert.False(security.HasError);
        }

        /// <summary>
        /// Diagnostics renders checks and daemon config.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DiagnosticsRendersChecksAndDaemonConfig()
        {
            using var session = new FrontendTestSession();
            var security = session.Security;
            session.Connection.Diagnostics = new DiagnosticsResponse
            {
                DaemonVersion = "0.2.0",
                GeneratedAt = DateTimeOffset.UtcNow,
                Checks =
                [
                    new DiagnosticCheck
                    {
                        Id = "storage.root",
                        Label = "存储根目录",
                        Status = DiagnosticStatus.Ok,
                        Detail = "/var/lib/dn42-daemon"
                    },
                    new DiagnosticCheck
                    {
                        Id = "bird.root",
                        Label = "Bird 配置根",
                        Status = DiagnosticStatus.Error,
                        Detail = "目录不存在",
                        Remedy = "创建 /etc/bird"
                    }
                ]
            };
            session.Connection.DaemonConfig = new DaemonConfigView
            {
                NodeName = "cn1",
                NetworkBackend = "ifupdown",
                BirdRoot = "/etc/bird"
            };

            await security.RunDiagnosticsCommand.ExecuteAsync(null);

            Assert.False(security.HasError);
            Assert.True(security.HasDiagnostics);
            Assert.Equal(2, security.Diagnostics.Count);
            Assert.True(security.Diagnostics[0].IsOk);
            Assert.True(security.Diagnostics[1].IsError);
            Assert.True(security.Diagnostics[1].HasRemedy);
            Assert.Contains("1 个错误", security.DiagnosticsSummary, StringComparison.Ordinal);
            Assert.Contains("cn1", security.DaemonConfigText, StringComparison.Ordinal);
            Assert.Contains("ifupdown", security.DaemonConfigText, StringComparison.Ordinal);
        }
    }
}
