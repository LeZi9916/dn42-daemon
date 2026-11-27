using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Daemon.Bird;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>Exercises the BIRD query service against a real Unix stream with controlled CLI replies.</summary>
public sealed class BirdLookingGlassTests
{
    /// <summary>Gets whether the test platform supports the Unix socket fixture.</summary>
    public static bool SupportsUnixSockets => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    /// <summary>Publishes only complete batches, retains failed samples and expires them by monotonic time.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact(Skip = "The fixture requires Linux or macOS Unix sockets.", SkipUnless = nameof(SupportsUnixSockets))]
    public async Task SnapshotRemainsAtomicAcrossFailedRefreshAndRecovery()
    {
        using var test = TestDeadline();
        using var server = new BirdTestSocket();
        var clock = new SampleClock();
        await using var glass = CreateGlass(server, clock);
        Assert.Throws<BirdCommandException>(() => glass.ReadStatus(includeDetails: true));

        var refresh = glass.RefreshAsync(test.Token);
        using var collector = await server.AcceptAsync(test.Token);
        await AuthorizeAsync(collector, test.Token);
        await SupplySnapshotAsync(collector, "192.0.2.4", test.Token);
        await refresh;
        var sample = glass.ReadStatus(includeDetails: true);
        Assert.Equal(clock.GetUtcNow(), sample.SampledAt);
        Assert.Equal("192.0.2.4", sample.Status.RouterId);
        Assert.False(sample.Stale);
        Assert.False(collector.HasInput);
        Assert.False(server.HasPendingConnection);

        clock.Advance(TimeSpan.FromSeconds(15));
        refresh = glass.RefreshAsync(test.Token);
        Assert.Equal("show status", await collector.ReadAsync(test.Token));
        await collector.SendAsync("1000-BIRD 2.17.4\n1011-Router ID is 192.0.2.5\n0013 Daemon is up and running\n", test.Token);
        Assert.Equal("show protocols all", await collector.ReadAsync(test.Token));
        await collector.SendAsync("8004 Reconfigured during command\n", test.Token);
        await refresh;
        Assert.Null(await collector.ReadAsync(test.Token));
        Assert.Equal(sample.SampledAt, glass.ReadStatus(includeDetails: true).SampledAt);
        Assert.Equal(sample.Status.RouterId, glass.ReadStatus(includeDetails: true).Status.RouterId);
        Assert.True(glass.ReadStatus(includeDetails: true).Stale);

        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Throws<BirdCommandException>(() => glass.ReadStatus(includeDetails: true));

        refresh = glass.RefreshAsync(test.Token);
        using var recovered = await server.AcceptAsync(test.Token);
        await AuthorizeAsync(recovered, test.Token);
        await SupplySnapshotAsync(recovered, "192.0.2.6", test.Token);
        await refresh;
        Assert.Equal("192.0.2.6", glass.ReadStatus(includeDetails: true).Status.RouterId);
        Assert.False(glass.ReadStatus(includeDetails: true).Stale);
    }

    /// <summary>Applies the route limit to complete paths and reuses connections after successful queries.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact(Skip = "The fixture requires Linux or macOS Unix sockets.", SkipUnless = nameof(SupportsUnixSockets))]
    public async Task RouteQueriesHandleAlternatePathsAndReuseCompleteSessions()
    {
        using var test = TestDeadline();
        using var server = new BirdTestSocket();
        await using var glass = CreateGlass(server);
        var routes = glass.ReadRoutesAsync(new BirdRoutesRequest { Limit = 2 }, test.Token);
        using var ipv4 = await server.AcceptAsync(test.Token);
        await AuthorizeAsync(ipv4, test.Token);
        Assert.Equal("show route table 'master4' all", await ipv4.ReadAsync(test.Token));
        await ipv4.SendAsync(
            "1007-Table master4:\n 172.20.0.0/16        unicast [bgp4 12:34:56] * (100) [AS4242421234i]\n" +
            " \tvia 172.20.0.1 on eth0\n1012-\tBGP.as_path: 4242421234\n \tBGP.community: (64512,1)\n" +
            " \t\t(64512,2)\n \tBGP.large_community: (4242421234, 10, 20)\n" +
            "1007-                     unicast [backup4 12:34:57] (80)\n \tvia 172.20.0.2 on eth0\n" +
            " 172.21.0.0/16        blackhole [static4 12:34:58] * (200)\n0000 \n",
            test.Token);
        var limited = await routes;
        Assert.True(limited.Truncated);
        Assert.Equal(2, limited.Routes.Count);
        Assert.All(limited.Routes, static route => Assert.Equal("172.20.0.0/16", route.Prefix));
        Assert.Equal("172.20.0.1", limited.Routes[0].NextHop);
        Assert.Equal("100", limited.Routes[0].Metric);
        Assert.Equal("4242421234", limited.Routes[0].AsPath);
        Assert.Equal("(64512,1) (64512,2) (4242421234, 10, 20)", limited.Routes[0].Communities);
        Assert.DoesNotContain("172.21", limited.Raw, StringComparison.Ordinal);
        Assert.Null(await ipv4.ReadAsync(test.Token));

        var request = new BirdRoutesRequest { Table = "master6", Prefix = "FD00::/64" };
        routes = glass.ReadRoutesAsync(request, test.Token);
        using var ipv6 = await server.AcceptAsync(test.Token);
        await AuthorizeAsync(ipv6, test.Token);
        Assert.Equal("show route table 'master6' for fd00::/64 all", await ipv6.ReadAsync(test.Token));
        await ipv6.SendAsync(
            "1007-Table master6:\n fd00::/64            unicast [bgp6 12:35:00] * (100)\n" +
            "1012-\tbgp_next_hop: fe80::1\n \tbgp_path: 4242421234 4242424321\n \tbgp_large_community: (4242421234, 1, 2)\n0000 \n",
            test.Token);
        var match = await routes;
        Assert.False(match.Truncated);
        Assert.Equal("fe80::1", Assert.Single(match.Routes).NextHop);
        Assert.Equal("4242421234 4242424321", match.Routes[0].AsPath);
        Assert.Equal("(4242421234, 1, 2)", match.Routes[0].Communities);

        routes = glass.ReadRoutesAsync(request, test.Token);
        Assert.Equal("show route table 'master6' for fd00::/64 all", await ipv6.ReadAsync(test.Token));
        await ipv6.SendAsync("8001 Network not found\n", test.Token);
        Assert.Empty((await routes).Routes);
        Assert.False(server.HasPendingConnection);
    }

    /// <summary>Caps the bytes read even when a single unterminated line exceeds the budget.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact(Skip = "The fixture requires Linux or macOS Unix sockets.", SkipUnless = nameof(SupportsUnixSockets))]
    public async Task ByteLimitDropsTheFinalIncompleteRoute()
    {
        using var test = TestDeadline();
        using var server = new BirdTestSocket();
        await using var glass = CreateGlass(server);
        var query = glass.ReadRoutesAsync(new BirdRoutesRequest(), test.Token);
        using var session = await server.AcceptAsync(test.Token);
        await AuthorizeAsync(session, test.Token);
        Assert.Equal("show route table 'master4' all", await session.ReadAsync(test.Token));
        const string completeStart = "1007-192.0.2.0/24 blackhole [static4 12:34:56] * (200)\n";
        const string incompleteStart = " 198.51.100.0/24 blackhole [static4 12:34:56] * (200)\n1012-";
        var bytes = new string('x', (1024 * 1024) - completeStart.Length - incompleteStart.Length);
        await session.SendAsync(completeStart + incompleteStart + bytes, test.Token);
        var reply = await query;
        Assert.True(reply.Truncated);
        Assert.Equal("192.0.2.0/24", Assert.Single(reply.Routes).Prefix);
        Assert.DoesNotContain("198.51.100.0", reply.Raw, StringComparison.Ordinal);
        Assert.Null(await session.ReadAsync(test.Token));
    }

    /// <summary>Closes a session when the CLI rejects restriction or a command misses its deadline.</summary>
    /// <returns>The asynchronous test.</returns>
    [Fact(Skip = "The fixture requires Linux or macOS Unix sockets.", SkipUnless = nameof(SupportsUnixSockets))]
    public async Task HandshakeFailureAndTimeoutBothForceAReconnect()
    {
        using var test = TestDeadline();
        using var server = new BirdTestSocket();
        await using var glass = CreateGlass(server);
        var query = glass.ReadRawAsync(new BirdRawRequest { Command = BirdCommandKind.Memory }, true, test.Token);
        using var rejected = await server.AcceptAsync(test.Token);
        await rejected.SendAsync("0001 BIRD 2.17.4 ready.\n", test.Token);
        Assert.Equal("restrict", await rejected.ReadAsync(test.Token));
        await rejected.SendAsync("8007 Access denied\n", test.Token);
        await Assert.ThrowsAsync<BirdCommandException>(() => query);
        Assert.Null(await rejected.ReadAsync(test.Token));

        query = glass.ReadRawAsync(new BirdRawRequest { Command = BirdCommandKind.Memory }, true, test.Token);
        using var slow = await server.AcceptAsync(test.Token);
        await AuthorizeAsync(slow, test.Token);
        Assert.Equal("show memory", await slow.ReadAsync(test.Token));
        await slow.SendAsync("1018-Memory", test.Token);
        var timeout = await Assert.ThrowsAsync<BirdCommandException>(() => query);
        Assert.Contains("deadline", timeout.Message, StringComparison.Ordinal);
        Assert.Null(await slow.ReadAsync(test.Token));

        query = glass.ReadRawAsync(new BirdRawRequest { Command = BirdCommandKind.Memory }, true, test.Token);
        using var recovered = await server.AcceptAsync(test.Token);
        await AuthorizeAsync(recovered, test.Token);
        Assert.Equal("show memory", await recovered.ReadAsync(test.Token));
        await recovered.SendAsync("1018-Memory available\n0000 \n", test.Token);
        Assert.Equal("Memory available\n", (await query).Raw);
    }

    /// <summary>Creates the test service with its configured Unix socket.</summary>
    /// <param name="server">The listening fake BIRD daemon.</param>
    /// <param name="clock">Optional controlled clock.</param>
    /// <returns>The initialized service.</returns>
    private static BirdLookingGlass CreateGlass(BirdTestSocket server, TimeProvider? clock = null)
    {
        return new BirdLookingGlass(new BirdOptions { QuerySocketPath = server.Path }, NullLogger<BirdLookingGlass>.Instance, clock);
    }

    /// <summary>Creates a bounded lifetime for socket test operations.</summary>
    /// <returns>The deadline linked to the xUnit test.</returns>
    internal static CancellationTokenSource TestDeadline()
    {
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(20));
        return deadline;
    }

    /// <summary>Completes the BIRD restriction handshake.</summary>
    /// <param name="connection">The accepted CLI session.</param>
    /// <param name="cancellationToken">Cancellation of the test.</param>
    /// <returns>A task that completes when the BIRD handshake is sent.</returns>
    internal static async Task AuthorizeAsync(BirdTestSocket.Connection connection, CancellationToken cancellationToken)
    {
        await connection.SendAsync("00", cancellationToken);
        await connection.SendAsync("01 BIRD 2.17.4 ready.\n", cancellationToken);
        Assert.Equal("restrict", await connection.ReadAsync(cancellationToken));
        await connection.SendAsync("0016 Access restricted\n", cancellationToken);
    }

    /// <summary>Serves an isolated snapshot with one BGP neighbor and one device protocol.</summary>
    /// <param name="connection">The collector session.</param>
    /// <param name="routerId">Router identity to report.</param>
    /// <param name="cancellationToken">Cancellation of the test.</param>
    /// <returns>A task that completes once both query replies are sent.</returns>
    internal static async Task SupplySnapshotAsync(
        BirdTestSocket.Connection connection, string routerId, CancellationToken cancellationToken)
    {
        Assert.Equal("show status", await connection.ReadAsync(cancellationToken));
        await connection.SendAsync("1000-BIRD 2.17.4\n+unsolicited log line\n1011-Router ID", cancellationToken);
        await connection.SendAsync(
            $" is {routerId}\n Current server time is 2026-11-27 00:00:00\n0013 Daemon is up and running\n",
            cancellationToken);
        Assert.Equal("show protocols all", await connection.ReadAsync(cancellationToken));
        await connection.SendAsync(
            "2002-Name       Proto      Table      State  Since         Info\n" +
            "1002-test_peer  BGP        ---        up     12:34:56      Established\n" +
            "1006-  BGP state:          Established\n     Neighbor address: fe80::1%wg0\n     Neighbor AS:      4242421234\n" +
            "1002-device1    Device     ---        up     12:34:56\n0000 \n",
            cancellationToken);
    }

    /// <summary>Controllable UTC and monotonic time for snapshot age checks.</summary>
    private sealed class SampleClock : TimeProvider
    {
        /// <summary>Clock ticks measured from the start of the test.</summary>
        private long _ticks;

        /// <inheritdoc />
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        /// <inheritdoc />
        public override long GetTimestamp()
        {
            return Interlocked.Read(ref _ticks);
        }

        /// <inheritdoc />
        public override DateTimeOffset GetUtcNow()
        {
            return DateTimeOffset.UnixEpoch.AddTicks(GetTimestamp());
        }

        /// <summary>Advances the clock without waiting for wall time.</summary>
        /// <param name="elapsed">The interval to advance.</param>
        public void Advance(TimeSpan elapsed)
        {
            Interlocked.Add(ref _ticks, elapsed.Ticks);
        }
    }
}
