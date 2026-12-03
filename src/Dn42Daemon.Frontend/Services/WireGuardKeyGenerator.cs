using Org.BouncyCastle.Math.EC.Rfc7748;
using System.Security.Cryptography;

namespace Dn42Daemon.Frontend.Services;

/// <summary>Generates WireGuard key pairs in the standard 32-byte base64 format.</summary>
public static class WireGuardKeyGenerator
{
    /// <summary>Derives the public key for an imported WireGuard private key.</summary>
    /// <param name="value">The 32-byte base64 private key.</param>
    /// <returns>The corresponding base64 public key.</returns>
    /// <exception cref="ArgumentException">The supplied value is not a WireGuard key.</exception>
    internal static string DerivePublicKey(string value)
    {
        Span<byte> privateKey = stackalloc byte[X25519.ScalarSize];
        Span<byte> publicKey = stackalloc byte[X25519.PointSize];
        try
        {
            if (!Convert.TryFromBase64String(value, privateKey, out var written) || written != privateKey.Length)
            {
                throw new ArgumentException("Invalid WireGuard key.", nameof(value));
            }

            X25519.ClampPrivateKey(privateKey);
            X25519.GeneratePublicKey(privateKey, publicKey);
            return Convert.ToBase64String(publicKey);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateKey);
        }
    }

    /// <summary>Creates a private key and derives its corresponding public key.</summary>
    /// <returns>Base64-encoded private and public keys.</returns>
    /// <exception cref="CryptographicException">The system random number generator fails.</exception>
    public static (string PrivateKey, string PublicKey) Generate()
    {
        Span<byte> privateKey = stackalloc byte[X25519.ScalarSize];
        Span<byte> publicKey = stackalloc byte[X25519.PointSize];
        try
        {
            RandomNumberGenerator.Fill(privateKey);
            X25519.ClampPrivateKey(privateKey);
            X25519.GeneratePublicKey(privateKey, publicKey);
            return (Convert.ToBase64String(privateKey), Convert.ToBase64String(publicKey));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(privateKey);
        }
    }
}
