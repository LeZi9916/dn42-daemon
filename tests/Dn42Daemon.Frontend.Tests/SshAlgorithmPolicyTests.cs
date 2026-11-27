using Dn42Daemon.Client;
using Renci.SshNet;
using Renci.SshNet.Common;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Dn42Daemon.Frontend.Tests;

/// <summary>Verifies the SSH negotiation allowlists and patched receive path.</summary>
public sealed class SshAlgorithmPolicyTests
{
    /// <summary>Checks the actual SSH.NET negotiation lists exclude legacy methods.</summary>
    [Fact]
    public void NegotiationKeepsOnlyApprovedAlgorithms()
    {
        using var key = CreateRsaKeyFile();
        using var authentication = new PrivateKeyAuthenticationMethod("dn42", key);
        var connection = new ConnectionInfo("example.net", 22, "dn42", authentication);

        SshAlgorithmPolicy.Apply(connection);

        Assert.Contains("curve25519-sha256", connection.KeyExchangeAlgorithms.Keys);
        Assert.DoesNotContain(connection.KeyExchangeAlgorithms.Keys,
            static algorithm => algorithm.EndsWith("-sha1", StringComparison.Ordinal));
        Assert.Equal(3, connection.Encryptions.Count);
        Assert.All(connection.Encryptions.Values, static encryption => Assert.True(encryption.IsAead));
        Assert.DoesNotContain("hmac-sha1", connection.HmacAlgorithms.Keys);
        Assert.DoesNotContain("ssh-rsa", connection.HostKeyAlgorithms.Keys);
        Assert.Contains("rsa-sha2-512", connection.HostKeyAlgorithms.Keys);
        Assert.Equal(["none"], connection.CompressionAlgorithms.Keys);
    }

    /// <summary>Checks a selected RSA credential cannot offer its legacy SHA-1 signature.</summary>
    [Fact]
    public void RsaUserAuthenticationKeepsSha2Only()
    {
        using var key = CreateRsaKeyFile();

        var approved = SshAlgorithmPolicy.RestrictKey(key);

        Assert.Contains(approved.HostKeyAlgorithms, static algorithm => algorithm.Name == "rsa-sha2-512");
        Assert.Contains(approved.HostKeyAlgorithms, static algorithm => algorithm.Name == "rsa-sha2-256");
        Assert.DoesNotContain(approved.HostKeyAlgorithms, static algorithm => algorithm.Name == "ssh-rsa");
    }

    /// <summary>Checks that channel credit follows reads and the total output cap survives draining.</summary>
    /// <returns>A task representing the stream verification.</returns>
    [Fact]
    public async Task PatchedPipeReturnsCreditOnReadsAndRejectsExcessAtIngress()
    {
        var credits = new List<int>();
        using var pipe = CreateBoundedPipe(5, credits.Add);
        pipe.Write([1, 2, 3]);
        Assert.Empty(credits);

        var consumed = new byte[3];
        Assert.Equal(3, await pipe.ReadAsync(consumed.AsMemory(), TestContext.Current.CancellationToken));
        Assert.Equal(new byte[] { 1, 2, 3 }, consumed);
        Assert.Equal([3], credits);

        Assert.Throws<SshConnectionException>(() => pipe.Write([4, 5, 6]));
        pipe.Write([4, 5]);
        Assert.Equal(2, pipe.Read(consumed.AsSpan(0, 2)));
        Assert.Equal([3, 2], credits);
    }

    /// <summary>Constructs an ephemeral RSA key in the same format accepted by the desktop client.</summary>
    /// <returns>The parsed SSH private key.</returns>
    private static PrivateKeyFile CreateRsaKeyFile()
    {
        using var rsa = RSA.Create(2048);
        var encoded = Encoding.ASCII.GetBytes(rsa.ExportRSAPrivateKeyPem());
        try
        {
            using var stream = new MemoryStream(encoded);
            return new PrivateKeyFile(stream);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encoded);
        }
    }

    /// <summary>Accesses the pinned patch's internal bounded-pipe constructor for its ingress regression test.</summary>
    /// <param name="maximumOutput">The total permitted byte count.</param>
    /// <param name="returnReceiveCredit">Records read credit granted to a channel.</param>
    /// <returns>The bounded stream.</returns>
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    private static extern PipeStream CreateBoundedPipe(int maximumOutput, Action<int> returnReceiveCredit);
}
