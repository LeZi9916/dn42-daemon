using Dn42Daemon.Core.Networking.Persistence;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for the network persistence backend factory.
/// </summary>
public sealed class NetworkPersistenceBackendFactoryTests
{
    /// <summary>
    /// Creates the expected backend implementation for every supported name.
    /// </summary>
    /// <param name="name">Backend name.</param>
    /// <param name="expectedType">Expected implementation type.</param>
    [Theory]
    [InlineData(NetworkBackendNames.Ifupdown, typeof(IfupdownBackend))]
    [InlineData(NetworkBackendNames.SystemdNetworkd, typeof(SystemdNetworkdBackend))]
    [InlineData(NetworkBackendNames.Netplan, typeof(NetplanBackend))]
    [InlineData(NetworkBackendNames.NetworkManager, typeof(NetworkManagerBackend))]
    [InlineData(NetworkBackendNames.RuntimeOnly, typeof(RuntimeOnlyBackend))]
    public void CreatesExpectedBackend(string name, Type expectedType)
    {
        var backend = NetworkPersistenceBackendFactory.Create(name, new IfupdownScriptedProcessRunner());

        Assert.IsType(expectedType, backend);
        Assert.Equal(name, backend.Name);
    }

    /// <summary>
    /// Rejects unsupported backend names.
    /// </summary>
    [Fact]
    public void RejectsUnsupportedBackend()
    {
        Assert.Throws<ArgumentException>(
            () => NetworkPersistenceBackendFactory.Create("networkd", new IfupdownScriptedProcessRunner()));
    }

    /// <summary>
    /// Rejects a null process runner.
    /// </summary>
    [Fact]
    public void RejectsNullRunner()
    {
        Assert.Throws<ArgumentNullException>(
            () => NetworkPersistenceBackendFactory.Create(NetworkBackendNames.Ifupdown, null!));
    }
}
