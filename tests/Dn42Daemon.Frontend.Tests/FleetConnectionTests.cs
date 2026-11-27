using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Frontend.Services;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Exercises local SSH enrollment and the fleet connection entry point.</summary>
public sealed class FleetConnectionTests
{
    /// <summary>A canonical test SSH host key fingerprint.</summary>
    internal const string HostPin = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    /// <summary>
    /// Imported settings are ignored and only an explicitly saved local profile enables SSH.
    /// </summary>
    /// <returns>A task representing the test.</returns>
    [Fact]
    public async Task ConnectUsesOnlyTheLocallyEnrolledProfile()
    {
        using var session = new FrontendTestSession();
        await session.Connection.DisconnectAsync();
        var nodeName = session.Fleet.Nodes.First().Name;
        var existing = session.Service.Snapshot!.Nodes[nodeName];
        session.Service.Snapshot.Nodes[nodeName] = new NodeConfiguration
        {
            Name = nodeName,
            Identity = existing.Identity,
            Connection = new NodeConnectionSettings
            {
                UseSshTunnel = true,
                SshHost = "unapproved.example",
                SshUser = "operator",
                ClientSshPrivateKeyPath = "/unapproved/key"
            }
        };
        session.Fleet.Load(session.Service.Snapshot);
        session.Fleet.SelectedNode = session.Fleet.Nodes.First();
        var connection = session.Fleet.Connection;

        Assert.False(connection.CanConnect);
        Assert.Equal(NodeEndpoint.NotConfigured, connection.AddressText);

        connection.EditProfileCommand.Execute(null);
        connection.SshHost = "approved.example";
        connection.SshUser = "operator";
        connection.SshHostKeyFingerprint = "not-a-sha256-fingerprint";
        connection.SshAgentKeyFingerprint = HostPin;
        await connection.SaveProfileCommand.ExecuteAsync(null);
        Assert.True(connection.HasError);
        Assert.Null(session.ProfileStore.Find(nodeName));

        connection.SshHostKeyFingerprint = HostPin;
        await connection.SaveProfileCommand.ExecuteAsync(null);
        Assert.True(connection.CanConnect);
        await connection.ConnectCommand.ExecuteAsync(null);
        Assert.True(connection.IsConnected);
        Assert.Equal("approved.example", session.Connection.ActiveProfile!.SshHost);
        Assert.Equal(HostPin, session.Connection.ActiveProfile.SshAgentKeyFingerprint);

        await connection.DisconnectCommand.ExecuteAsync(null);
        Assert.False(session.Connection.IsNodeConnected(nodeName));
    }
}
