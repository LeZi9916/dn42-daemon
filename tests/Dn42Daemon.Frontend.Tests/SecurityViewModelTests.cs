using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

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
    public void RefreshShowsIdentityAndMatchesPinnedFingerprint()
    {
        using var session = new FrontendTestSession();
        var security = session.Security;

        security.RefreshCommand.Execute(null);

        Assert.False(security.HasError);
        Assert.True(security.HasIdentity);
        Assert.Equal("cn1", security.NodeNameText);
        Assert.Equal("0.1.0-test", security.DaemonVersionText);
        Assert.Equal("v2", security.ApiVersionText);
        Assert.Equal("2", security.ProtocolVersionText);
        Assert.Equal("test-operator · 管理员", security.ActorRoleText);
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
        security.RefreshCommand.Execute(null);

        Assert.False(security.HasDiagnostics);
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
            BirdRoot = "/etc/bird",
            GpgBinary = "/daemon/audit-gpg"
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
        Assert.DoesNotContain("/daemon/audit-gpg", security.DaemonConfigText, StringComparison.Ordinal);
    }
}
