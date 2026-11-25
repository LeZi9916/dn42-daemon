using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking.Persistence;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for the shared physical persistence hook script.
/// </summary>
public sealed class NetworkHookScriptTests
{
    /// <summary>
    /// Generates idempotent address, MTU and link-state commands for every entry.
    /// </summary>
    [Fact]
    public void BuildsDeterministicHookWithAddressesAndState()
    {
        var script = NetworkHookScript.Build(
        [
            new NetworkHookEntry
            {
                Name = "eth0",
                Mtu = 1500,
                Addresses = ["10.100.0.1/32"],
                DesiredState = DesiredPresence.Up,
                IncludeAddresses = true
            },
            new NetworkHookEntry
            {
                Name = "dummy0",
                Mtu = 1420,
                DesiredState = DesiredPresence.Down,
                IncludeAddresses = false
            }
        ]);

        var normalized = NetworkBackendTestEnvironment.Normalize(script);
        Assert.StartsWith("#!/bin/sh\n# Managed by dn42-daemon\n", normalized, StringComparison.Ordinal);
        Assert.Contains("apply_interface()", normalized, StringComparison.Ordinal);
        Assert.Contains("        dummy0)\n", normalized, StringComparison.Ordinal);
        Assert.Contains("        eth0)\n", normalized, StringComparison.Ordinal);
        Assert.Contains("ip link set dev \"$1\" mtu 1500", normalized, StringComparison.Ordinal);
        Assert.Contains("ip addr replace 10.100.0.1/32 dev \"$1\"", normalized, StringComparison.Ordinal);
        Assert.Contains("ip link set dev \"$1\" down", normalized, StringComparison.Ordinal);
        Assert.Contains("[ \"$2\" = \"up\" ] || exit 0", normalized, StringComparison.Ordinal);
        Assert.Contains("apply_interface \"eth0\"", normalized, StringComparison.Ordinal);
        Assert.DoesNotContain("password", normalized, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Orders interface blocks by name regardless of input order.
    /// </summary>
    [Fact]
    public void OrdersEntriesByName()
    {
        var script = NetworkHookScript.Build(
        [
            new NetworkHookEntry { Name = "wg0", DesiredState = DesiredPresence.Up },
            new NetworkHookEntry { Name = "eth0", DesiredState = DesiredPresence.Up }
        ]);
        var normalized = NetworkBackendTestEnvironment.Normalize(script);

        Assert.True(
            normalized.IndexOf("        eth0)", StringComparison.Ordinal) <
            normalized.IndexOf("        wg0)", StringComparison.Ordinal));
    }
}
