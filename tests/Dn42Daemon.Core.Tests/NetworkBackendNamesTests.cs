using Dn42Daemon.Core.Networking.Persistence;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for canonical network backend names.
/// </summary>
public sealed class NetworkBackendNamesTests
{
    /// <summary>
    /// Parses every supported backend name without regard to case.
    /// </summary>
    /// <param name="value">Input value.</param>
    /// <param name="expected">Expected backend kind.</param>
    [Theory]
    [InlineData("ifupdown", NetworkPersistenceBackendKind.Ifupdown)]
    [InlineData("systemd-networkd", NetworkPersistenceBackendKind.SystemdNetworkd)]
    [InlineData("SYSTEMD-NETWORKD", NetworkPersistenceBackendKind.SystemdNetworkd)]
    [InlineData("netplan", NetworkPersistenceBackendKind.Netplan)]
    [InlineData("NetworkManager", NetworkPersistenceBackendKind.NetworkManager)]
    [InlineData("runtime-only", NetworkPersistenceBackendKind.RuntimeOnly)]
    public void TryParseSupportsCanonicalNames(string value, NetworkPersistenceBackendKind expected)
    {
        Assert.True(NetworkBackendNames.TryParse(value, out var kind));
        Assert.Equal(expected, kind);
    }

    /// <summary>
    /// Rejects unknown and empty backend names.
    /// </summary>
    /// <param name="value">Input value.</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("networkd")]
    [InlineData("nm")]
    [InlineData("ifup")]
    public void TryParseRejectsUnknownNames(string? value)
    {
        Assert.False(NetworkBackendNames.TryParse(value, out _));
    }

    /// <summary>
    /// Formats the canonical name and supported list.
    /// </summary>
    [Fact]
    public void ToNameAndFormatSupportedReturnCanonicalValues()
    {
        Assert.Equal("systemd-networkd", NetworkBackendNames.ToName(NetworkPersistenceBackendKind.SystemdNetworkd));
        Assert.Equal("networkmanager", NetworkBackendNames.ToName(NetworkPersistenceBackendKind.NetworkManager));
        var supported = NetworkBackendNames.FormatSupported();
        Assert.Contains("ifupdown", supported, StringComparison.Ordinal);
        Assert.Contains("systemd-networkd", supported, StringComparison.Ordinal);
        Assert.Contains("netplan", supported, StringComparison.Ordinal);
        Assert.Contains("networkmanager", supported, StringComparison.Ordinal);
        Assert.Contains("runtime-only", supported, StringComparison.Ordinal);
    }
}
