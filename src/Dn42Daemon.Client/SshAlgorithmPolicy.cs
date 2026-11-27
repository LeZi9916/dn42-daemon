using Renci.SshNet;
using Renci.SshNet.Security;

namespace Dn42Daemon.Client;

/// <summary>Limits management connections to approved SSH algorithms.</summary>
internal static class SshAlgorithmPolicy
{
    /// <summary>Contains approved ephemeral key exchange methods, including upstream hybrid methods.</summary>
    private static readonly HashSet<string> s_keyExchanges = new(StringComparer.Ordinal)
    {
        "mlkem768x25519-sha256",
        "sntrup761x25519-sha512",
        "sntrup761x25519-sha512@openssh.com",
        "curve25519-sha256",
        "curve25519-sha256@libssh.org",
        "ecdh-sha2-nistp256",
        "ecdh-sha2-nistp384",
        "ecdh-sha2-nistp521",
        "diffie-hellman-group14-sha256",
        "diffie-hellman-group16-sha512",
        "diffie-hellman-group18-sha512"
    };

    /// <summary>Contains encryption methods providing authenticated encryption.</summary>
    private static readonly HashSet<string> s_ciphers = new(StringComparer.Ordinal)
    {
        "chacha20-poly1305@openssh.com",
        "aes128-gcm@openssh.com",
        "aes256-gcm@openssh.com"
    };

    /// <summary>Contains SHA-2 MACs for the SSH negotiation lists.</summary>
    private static readonly HashSet<string> s_macs = new(StringComparer.Ordinal)
    {
        "hmac-sha2-256",
        "hmac-sha2-512",
        "hmac-sha2-256-etm@openssh.com",
        "hmac-sha2-512-etm@openssh.com"
    };

    /// <summary>Contains approved public-key signature algorithms for pinned hosts and selected users.</summary>
    private static readonly HashSet<string> s_publicKeySignatures = new(StringComparer.Ordinal)
    {
        "ssh-ed25519",
        "ecdsa-sha2-nistp256",
        "ecdsa-sha2-nistp384",
        "ecdsa-sha2-nistp521",
        "rsa-sha2-256",
        "rsa-sha2-512",
        "ssh-ed25519-cert-v01@openssh.com",
        "ecdsa-sha2-nistp256-cert-v01@openssh.com",
        "ecdsa-sha2-nistp384-cert-v01@openssh.com",
        "ecdsa-sha2-nistp521-cert-v01@openssh.com",
        "rsa-sha2-256-cert-v01@openssh.com",
        "rsa-sha2-512-cert-v01@openssh.com",
        "sk-ssh-ed25519@openssh.com",
        "sk-ecdsa-sha2-nistp256@openssh.com"
    };

    /// <summary>Contains the only allowed compression policy.</summary>
    private static readonly HashSet<string> s_compression = new(StringComparer.Ordinal) { "none" };

    /// <summary>Filters the negotiation lists while preserving SSH.NET's preference order.</summary>
    /// <param name="connection">The SSH connection settings to restrict before connecting.</param>
    /// <exception cref="DaemonClientException">A required class of algorithms is unavailable.</exception>
    internal static void Apply(ConnectionInfo connection)
    {
        Restrict(connection.KeyExchangeAlgorithms, s_keyExchanges);
        Restrict(connection.Encryptions, s_ciphers);
        Restrict(connection.HmacAlgorithms, s_macs);
        Restrict(connection.HostKeyAlgorithms, s_publicKeySignatures);
        Restrict(connection.CompressionAlgorithms, s_compression);
    }

    /// <summary>Filters the selected credential so the user authentication also excludes legacy signatures.</summary>
    /// <param name="key">The private key file or SSH agent identity.</param>
    /// <returns>A key source that advertises only approved signature algorithms.</returns>
    /// <exception cref="DaemonClientException">The key offers no approved signature algorithm.</exception>
    internal static IPrivateKeySource RestrictKey(IPrivateKeySource key)
    {
        var algorithms = key.HostKeyAlgorithms
            .Where(algorithm => s_publicKeySignatures.Contains(algorithm.Name))
            .ToArray();
        if (algorithms.Length == 0)
        {
            throw new DaemonClientException("ssh_key_algorithm_unsupported",
                "The selected SSH credential offers no approved signature algorithm.");
        }

        return new RestrictedKey(algorithms);
    }

    /// <summary>Removes algorithms outside the allowlist from one ordered negotiation list.</summary>
    /// <typeparam name="T">The library's algorithm implementation type.</typeparam>
    /// <param name="algorithms">The active negotiation list.</param>
    /// <param name="allowed">The approved names for the negotiation.</param>
    /// <exception cref="DaemonClientException">The filtered negotiation list is empty.</exception>
    private static void Restrict<T>(IDictionary<string, T> algorithms, HashSet<string> allowed)
    {
        foreach (var name in algorithms.Keys.Where(name => !allowed.Contains(name)).ToArray())
        {
            algorithms.Remove(name);
        }

        if (algorithms.Count == 0)
        {
            throw new DaemonClientException("ssh_algorithm_policy_unavailable",
                "The SSH library does not provide an approved negotiation algorithm.");
        }
    }

    /// <summary>Exposes only the approved host algorithm objects from one credential.</summary>
    /// <param name="HostKeyAlgorithms">The retained user authentication signature algorithms.</param>
    private sealed record RestrictedKey(IReadOnlyCollection<HostAlgorithm> HostKeyAlgorithms) : IPrivateKeySource;
}
