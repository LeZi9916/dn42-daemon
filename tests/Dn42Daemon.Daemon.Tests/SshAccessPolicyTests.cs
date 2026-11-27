using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Daemon.Hosting;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Dn42Daemon.Daemon.Tests;

/// <summary>
/// Verifies that only configured kernel peers get an application role and that revocation invalidates queued grants.
/// </summary>
public sealed class SshAccessPolicyTests
{
    /// <summary>
    /// A request must carry a known peer UID. HTTP headers and a root UID grant no remote access.
    /// </summary>
    [Fact]
    public void MissingUnknownAndRootPeersAreDenied()
    {
        var policy = new SshAccessPolicy(Policy("Admin"));
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Dn42-User"] = "dn42-alice";

        Assert.False(policy.TryAuthorize(context, out _));
        context.Features.Set(new SshPeerUidFeature(1002));
        Assert.False(policy.TryAuthorize(context, out _));
        context.Features.Set(new SshPeerUidFeature(0));
        Assert.False(policy.TryAuthorize(context, out _));
    }

    /// <summary>
    /// Resolves the actor and role exclusively from a known UID and the current policy.
    /// </summary>
    [Fact]
    public void KnownPeerGetsConfiguredActorAndRole()
    {
        var policy = new SshAccessPolicy(Policy("ReadOnly"));
        var context = PeerRequest();
        context.Request.Headers["X-Dn42-Role"] = "Admin";

        Assert.True(policy.TryAuthorize(context, out var principal));
        Assert.Equal("ssh:dn42-alice", principal.Actor);
        Assert.Equal(TrustRole.ReadOnly, principal.Role);
        Assert.True(policy.IsAuthorized(principal, TrustRole.ReadOnly));
        Assert.False(policy.IsAuthorized(principal, TrustRole.Admin));
    }

    /// <summary>
    /// A queued administrator grant stops authorizing on downgrade and stays invalid after re-adding the same role.
    /// </summary>
    [Fact]
    public void RoleChangesInvalidateEarlierGrants()
    {
        var policy = new SshAccessPolicy(Policy("Admin"));
        var context = PeerRequest();
        Assert.True(policy.TryAuthorize(context, out var original));

        policy.Replace(Policy("Admin"));
        Assert.True(policy.IsAuthorized(original, TrustRole.Admin));
        policy.Replace(Policy("ReadOnly"));
        Assert.False(policy.IsAuthorized(original, TrustRole.Admin));
        Assert.True(policy.TryAuthorize(context, out var downgraded));
        Assert.Equal(TrustRole.ReadOnly, downgraded.Role);
        policy.Replace(new SshAccessOptions());
        Assert.False(policy.TryAuthorize(context, out _));
        policy.Replace(Policy("Admin"));
        Assert.False(policy.IsAuthorized(original, TrustRole.Admin));
        Assert.True(policy.TryAuthorize(context, out var current));
        Assert.True(policy.IsAuthorized(current, TrustRole.Admin));
    }

    /// <summary>
    /// Malformed or mismatched replacements leave the active policy intact.
    /// </summary>
    [Fact]
    public void InvalidReplacementsDoNotChangeLiveAccess()
    {
        var policy = new SshAccessPolicy(Policy("Admin"), account => account == "dn42-alice" ? 1001U : null);
        var context = PeerRequest();
        Assert.True(policy.TryAuthorize(context, out var original));

        Assert.Throws<InvalidDataException>(() => policy.Replace(Policy("superuser")));
        Assert.Throws<InvalidDataException>(() => policy.Replace(Policy("Admin", 0)));
        Assert.Throws<InvalidDataException>(() => policy.Replace(Policy("Admin", 1002)));
        var duplicate = Policy("Admin");
        duplicate.Principals.Add(new SshAccessPrincipal { Uid = 1001, Account = "dn42-bob", Role = "Admin" });
        Assert.Throws<InvalidDataException>(() => policy.Replace(duplicate));
        Assert.True(policy.IsAuthorized(original, TrustRole.Admin));
    }

    /// <summary>
    /// Only the exact SSH exec selector is accepted for the bridge.
    /// </summary>
    /// <param name="command">An example SSH_ORIGINAL_COMMAND value.</param>
    /// <param name="expected">Whether the bridge accepts the value.</param>
    [Theory]
    [InlineData("dn42-api-v2", true)]
    [InlineData("dn42-api-v2 extra", false)]
    [InlineData("DN42-API-V2", false)]
    [InlineData("sftp", false)]
    [InlineData(null, false)]
    public void BridgeAcceptsOnlyItsExactSshCommand(string? command, bool expected)
    {
        Assert.Equal(expected, SshStdioBridge.IsExpectedCommand(command));
    }

    /// <summary>
    /// Builds an HTTP request context as seen by the authorized transport for the test actor.
    /// </summary>
    /// <returns>The test HTTP request context.</returns>
    private static DefaultHttpContext PeerRequest()
    {
        var context = new DefaultHttpContext();
        context.Features.Set(new SshPeerUidFeature(1001));
        return context;
    }

    /// <summary>
    /// Creates a single-account test policy.
    /// </summary>
    /// <param name="role">The configured role.</param>
    /// <param name="uid">The configured UID.</param>
    /// <returns>The test access policy.</returns>
    private static SshAccessOptions Policy(string role, uint uid = 1001)
    {
        return new SshAccessOptions
        {
            Principals = [new SshAccessPrincipal { Uid = uid, Account = "dn42-alice", Role = role }]
        };
    }
}
