using Dn42Daemon.Frontend.Services;
using Org.BouncyCastle.Crypto.Parameters;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Verifies newly created WireGuard keys use the standard encoding and derivation.</summary>
public sealed class WireGuardKeyGeneratorTests
{
    /// <summary>Pins the WireGuard private-key encoding and the relationship between the generated keys.</summary>
    [Fact]
    public void GeneratesMatchingClampedKeys()
    {
        var first = WireGuardKeyGenerator.Generate();
        var second = WireGuardKeyGenerator.Generate();
        var privateBytes = Convert.FromBase64String(first.PrivateKey);

        Assert.Equal(32, privateBytes.Length);
        Assert.Equal(0, privateBytes[0] & 7);
        Assert.Equal(64, privateBytes[^1] & 192);
        Assert.NotEqual(first.PrivateKey, second.PrivateKey);
        Assert.Equal(
            new X25519PrivateKeyParameters(privateBytes).GeneratePublicKey().GetEncoded(),
            Convert.FromBase64String(first.PublicKey));
    }
}
