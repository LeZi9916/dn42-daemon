using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for status view model.
    /// </summary>
    public sealed class StatusViewModelTests
    {
        /// <summary>
        /// Refresh loads bird status protocols and history.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RefreshLoadsBirdStatusProtocolsAndHistory()
        {
            using var session = new FrontendTestSession();
            var status = session.Status;
            var fake = session.Connection;
            fake.Protocols.Add(new BirdProtocolRow
            {
                Name = "peer_v4",
                Proto = "BGP",
                Table = "master4",
                State = "up",
                Since = "2026-01-01",
                Info = "Established"
            });
            fake.History.Add(new HistoryEntry
            {
                OperationId = "op-history",
                Actor = "pgp:0123",
                Action = "Apply",
                Timestamp = DateTimeOffset.UtcNow,
                Result = "Succeeded",
                Generation = 5,
                Summary = "更新 node.id"
            });

            await status.RefreshCommand.ExecuteAsync(null);

            Assert.False(status.HasError);
            Assert.True(status.HasBirdStatus);
            Assert.Equal("2.16.1", status.BirdVersion);
            Assert.Equal("172.20.0.1", status.RouterId);
            Assert.True(status.HasBirdRaw);
            Assert.Equal("1 个协议 · 其中 1 个 up", status.ProtocolSummary);
            var protocol = Assert.Single(status.Protocols);
            Assert.Equal("peer_v4", protocol.Name);
            Assert.Equal("up", protocol.State);
            var history = Assert.Single(status.History);
            Assert.Equal("op-history", history.OperationId);
            Assert.Equal("5", history.GenerationLabel);
            Assert.Equal("最近 1 条操作记录", status.HistorySummary);
            Assert.Contains("已刷新运行状态", status.StatusText, StringComparison.Ordinal);
        }

        /// <summary>
        /// Refresh keeps previous data and reports errors.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RefreshKeepsPreviousDataAndReportsErrors()
        {
            using var session = new FrontendTestSession();
            var status = session.Status;
            var fake = session.Connection;
            fake.Protocols.Add(new BirdProtocolRow { Name = "peer_v4", Proto = "BGP", State = "up" });
            await status.RefreshCommand.ExecuteAsync(null);
            Assert.False(status.HasError);

            fake.Failure = new DaemonClientException("http_error", "daemon unavailable");
            await status.RefreshCommand.ExecuteAsync(null);

            Assert.True(status.HasError);
            Assert.Contains("BIRD 状态", status.ErrorText, StringComparison.Ordinal);
            Assert.Contains("daemon unavailable", status.ErrorText, StringComparison.Ordinal);
            Assert.Equal("刷新完成，但部分数据获取失败。", status.StatusText);
            Assert.Single(status.Protocols);
            Assert.True(status.HasBirdStatus);
        }

        /// <summary>
        /// Refresh without connection reports actionable error.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RefreshWithoutConnectionReportsActionableError()
        {
            using var session = new FrontendTestSession();
            var status = session.Status;
            var fake = session.Connection;
            await fake.DisconnectAsync();

            Assert.False(status.IsConnected);
            Assert.False(status.RefreshCommand.CanExecute(null));

            await status.RefreshCommand.ExecuteAsync(null);

            Assert.True(status.HasError);
            Assert.Contains("尚未连接 daemon", status.ErrorText, StringComparison.Ordinal);
        }
    }
}
