using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.ViewModels;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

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
        var sampledAt = new DateTimeOffset(2026, 11, 27, 12, 34, 56, TimeSpan.Zero);
        fake.StatusMetadata = (sampledAt, false);
        fake.ProtocolMetadata = (sampledAt.AddSeconds(15), true);
        fake.Protocols.Add(new BirdProtocolRow
        {
            Name = "peer_v4",
            Proto = "BGP",
            Table = "master4",
            State = "up",
            Since = "2026-01-01",
            Info = "Established",
            NeighborAddress = "fe80::2%wg_peer",
            NeighborAsn = 4242421234,
            BgpState = "Established"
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
        Assert.Equal("fe80::2%wg_peer", protocol.NeighborAddress);
        Assert.Equal("AS4242421234", protocol.NeighborAsn);
        Assert.Equal("Established", protocol.BgpState);
        Assert.True(fake.RequestedProtocolDetails);
        Assert.Equal("2026-11-27 12:34:56 UTC", status.BirdSnapshot.SampledAtText);
        Assert.Equal("有效", status.BirdSnapshot.FreshnessText);
        Assert.Equal("2026-11-27 12:35:11 UTC", status.ProtocolSnapshot.SampledAtText);
        Assert.Contains("已过时", status.ProtocolSnapshot.FreshnessText, StringComparison.Ordinal);
        Assert.True(status.ProtocolSnapshot.ShowWarning);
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

        Assert.Equal("新鲜度未知", status.BirdSnapshot.FreshnessText);
        Assert.Equal("—", status.ProtocolSnapshot.SampledAtText);
        var sampledAt = new DateTimeOffset(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);
        fake.StatusMetadata = (sampledAt, false);
        fake.ProtocolMetadata = (sampledAt, false);
        await status.RefreshCommand.ExecuteAsync(null);

        fake.Failure = new DaemonClientException("bird_unavailable", "daemon unavailable");
        await status.RefreshCommand.ExecuteAsync(null);

        Assert.True(status.HasError);
        Assert.Contains("BIRD 状态", status.ErrorText, StringComparison.Ordinal);
        Assert.Contains("daemon unavailable", status.ErrorText, StringComparison.Ordinal);
        Assert.Equal("刷新完成，但部分数据获取失败。", status.StatusText);
        Assert.Single(status.Protocols);
        Assert.True(status.HasBirdStatus);
        Assert.Equal(sampledAt, status.BirdSnapshot.SampledAt);
        Assert.Equal(sampledAt, status.ProtocolSnapshot.SampledAt);
        Assert.Contains("快照不可用", status.BirdSnapshot.FreshnessText, StringComparison.Ordinal);
        Assert.True(status.ProtocolSnapshot.ShowWarning);

        fake.Failure = null;
        fake.StatusMetadata = (sampledAt.AddSeconds(15), false);
        fake.ProtocolMetadata = (sampledAt.AddSeconds(15), false);
        await status.RefreshCommand.ExecuteAsync(null);

        Assert.False(status.HasError);
        Assert.False(status.BirdSnapshot.ShowWarning);
        Assert.Equal(sampledAt.AddSeconds(15), status.ProtocolSnapshot.SampledAt);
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

    /// <summary>Routes queries to the selected or inferred IPv4 or IPv6 table.</summary>
    /// <param name="table">Optional explicitly selected table.</param>
    /// <param name="prefix">Optional destination prefix.</param>
    /// <param name="expectedTable">The table sent to the daemon.</param>
    /// <returns>A task that completes when the query is checked.</returns>
    [Theory]
    [InlineData("", "", "master4")]
    [InlineData("", "172.20.0.0/16", "master4")]
    [InlineData("", "fd00::/48", "master6")]
    [InlineData(" master6 ", "", "master6")]
    [InlineData("dn42_route_v6", "fd00::/48", "dn42_route_v6")]
    [InlineData("dn42_route_v4", "172.20.0.0/16", "dn42_route_v4")]
    public async Task RoutesUseTheSelectedOrInferredTable(string table, string prefix, string expectedTable)
    {
        using var session = new FrontendTestSession();
        var status = session.Status;
        status.RouteTable = table;
        status.RoutePrefix = prefix;
        status.RouteLimitText = "1200";
        var returnedPrefix = prefix.Length == 0 ? "172.20.0.0/16" : prefix;
        session.Connection.Routes = new BirdRoutesResponse
        {
            Routes = [new BirdRouteRow { Prefix = returnedPrefix }],
            Truncated = true
        };

        await status.QueryRoutesCommand.ExecuteAsync(null);

        var request = Assert.IsType<BirdRoutesRequest>(session.Connection.LastBirdRoutesRequest);
        Assert.Equal(expectedTable, request.Table);
        Assert.Equal(prefix.Length == 0 ? null : prefix, request.Prefix);
        Assert.Equal(1000, request.Limit);
        Assert.Equal(returnedPrefix, Assert.Single(status.Routes).Prefix);
        Assert.Contains(expectedTable, status.RouteSummary, StringComparison.Ordinal);
        Assert.True(status.RouteTruncated);
    }

    /// <summary>Rejects malformed prefixes and known routing table family mismatches locally.</summary>
    /// <param name="table">The proposed table.</param>
    /// <param name="prefix">The proposed prefix.</param>
    /// <param name="expectedError">The relevant part of the validation message.</param>
    /// <returns>A task that completes when validation is checked.</returns>
    [Theory]
    [InlineData("master4", "fd00::/48", "地址族不匹配")]
    [InlineData("master6", "172.20.0.0/16", "地址族不匹配")]
    [InlineData("master6", "fd00::", "CIDR")]
    public async Task InvalidRouteQueriesAreNotSent(string table, string prefix, string expectedError)
    {
        using var session = new FrontendTestSession();
        session.Status.RouteTable = table;
        session.Status.RoutePrefix = prefix;

        await session.Status.QueryRoutesCommand.ExecuteAsync(null);

        Assert.Contains(expectedError, session.Status.ErrorText, StringComparison.Ordinal);
        Assert.Equal(0, session.Connection.RoutesCount);
    }

    /// <summary>Prevents the previous node's Looking Glass data from appearing after a node switch.</summary>
    /// <returns>A task that completes after checking the switch.</returns>
    [Fact]
    public async Task SwitchingNodesClearsLookingGlassData()
    {
        using var session = new FrontendTestSession();
        session.Connection.Protocols.Add(new BirdProtocolRow { Name = "old_peer", Proto = "BGP" });
        session.Connection.Routes = new BirdRoutesResponse { Routes = [new BirdRouteRow { Prefix = "fd00::/48" }] };
        await session.Status.RefreshCommand.ExecuteAsync(null);
        await session.Status.QueryRoutesCommand.ExecuteAsync(null);
        Assert.True(session.Status.HasBirdStatus);
        Assert.Single(session.Status.Protocols);
        Assert.Single(session.Status.Routes);

        session.Connection.SimulateConnected("cn2");

        Assert.False(session.Status.HasBirdStatus);
        Assert.Empty(session.Status.Protocols);
        Assert.Empty(session.Status.Routes);
        Assert.Equal(BirdSnapshotViewModel.Empty, session.Status.BirdSnapshot);
        Assert.Equal(BirdSnapshotViewModel.Empty, session.Status.ProtocolSnapshot);
    }
}
