using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Tests local-only SSH profiles and secret scope boundaries.</summary>
public sealed class ConnectionProfileStoreTests
{
    /// <summary>
    /// Equal node names in different projects use distinct local records.
    /// </summary>
    [Fact]
    public void SameNodeNamesAreIsolatedByLocalProjectPath()
    {
        using var fixture = new TemporaryProject();
        var firstRoot = Path.Combine(fixture.Root, "project-one");
        var secondRoot = Path.Combine(fixture.Root, "project-two");
        var selectedRoot = firstRoot;
        var store = new ConnectionProfileStore(Path.Combine(fixture.Root, "local", "connections.json"), () => selectedRoot);
        store.SaveProfile(new ConnectionProfileModel
        {
            NodeName = "cn1",
            SshHost = "one.example",
            SshUser = "operator",
            SshAgentKeyFingerprint = FleetConnectionTests.HostPin,
            SshHostKeyFingerprint = FleetConnectionTests.HostPin
        });

        var firstPath = store.StorePath;
        var json = File.ReadAllText(firstPath);
        Assert.DoesNotContain("Passphrase", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("BaseUrl", json, StringComparison.OrdinalIgnoreCase);

        selectedRoot = secondRoot;
        Assert.NotEqual(firstPath, store.StorePath);
        Assert.Null(store.Find("cn1"));

        selectedRoot = firstRoot;
        Assert.Equal("one.example", store.Find("cn1")!.SshHost);
        Assert.True(store.Remove("cn1"));
        Assert.Null(store.Find("cn1"));
    }

    /// <summary>
    /// The local WireGuard key is unavailable after changing the project or the verified host pin.
    /// </summary>
    [Fact]
    public void WireGuardSecretsAreBoundToTheLocalProjectAndHostKey()
    {
        using var fixture = new TemporaryProject();
        var firstRoot = Path.Combine(fixture.Root, "project-one");
        var selectedRoot = firstRoot;
        var pin = FleetConnectionTests.HostPin;
        var vault = new SecretVault(Path.Combine(fixture.Root, "vault"), () => selectedRoot, _ => pin);
        vault.SetValue("cn1", "wg-key", "test-value");
        Assert.True(vault.TryGet("cn1", "wg-key", out var value));
        Assert.Equal("test-value", value);

        selectedRoot = Path.Combine(fixture.Root, "project-two");
        Assert.False(vault.TryGet("cn1", "wg-key", out _));
        selectedRoot = firstRoot;
        pin = "different-pin";
        Assert.False(vault.TryGet("cn1", "wg-key", out _));

        pin = FleetConnectionTests.HostPin;
        Assert.True(vault.TryGet("cn1", "wg-key", out _));
    }
}
