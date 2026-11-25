using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Trust;

namespace Dn42Daemon.Daemon.Admin
{
    /// <summary>
    /// Trust store mutations for the desktop client. Mirrors the <c>trust add|remove|list</c> CLI:
    /// PGP entries are imported into the daemon's GNUPGHOME to derive the fingerprint, SSH entries
    /// carry the authorized-key line. Every mutation bumps the trust version, which invalidates the
    /// other sessions; the acting session is re-based by the API router so it can seal its response.
    /// </summary>
    public sealed class TrustAdminService
    {
        private const int MaxNameLength = 64;
        private const int MaxKeyLength = 64 * 1024;

        private readonly TrustStore _trust;
        private readonly Func<string, CancellationToken, Task<string>>? _importPublicKey;

        public TrustAdminService(
            TrustStore trust,
            Func<string, CancellationToken, Task<string>>? importPublicKey)
        {
            ArgumentNullException.ThrowIfNull(trust);
            _trust = trust;
            _importPublicKey = importPublicKey;
        }

        public string Version => _trust.Version;

        public IReadOnlyList<TrustEntry> List()
        {
            return [.. _trust.Entries];
        }

        public async Task<TrustMutationResponse> AddAsync(
            TrustAddRequest request,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);

            var name = request.Name?.Trim() ?? string.Empty;
            if (name.Length == 0)
            {
                return Failure("name_required");
            }

            if (name.Length > MaxNameLength)
            {
                return Failure("name_too_long");
            }

            var role = string.Equals(request.Role, "admin", StringComparison.OrdinalIgnoreCase)
                ? TrustRole.Admin
                : TrustRole.ReadOnly;
            var method = request.Method?.Trim().ToLowerInvariant();
            TrustEntry entry;
            string? sshPublicKey = null;

            if (method == "pgp")
            {
                var armored = request.PublicKeyArmored?.Trim() ?? string.Empty;
                if (armored.Length == 0)
                {
                    return Failure("public_key_required");
                }

                if (armored.Length > MaxKeyLength)
                {
                    return Failure("public_key_too_large");
                }

                if (_importPublicKey is null)
                {
                    return Failure("gpg_unavailable");
                }

                string fingerprint;
                try
                {
                    fingerprint = await _importPublicKey(armored, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception) when (exception is InvalidOperationException or IOException or TimeoutException)
                {
                    return Failure("invalid_public_key: " + exception.Message);
                }

                if (string.IsNullOrWhiteSpace(fingerprint))
                {
                    return Failure("invalid_public_key");
                }

                entry = new TrustEntry
                {
                    Name = name,
                    Method = AuthenticationMethod.OpenPgp,
                    Identity = "pgp:" + fingerprint.Trim().ToUpperInvariant(),
                    Role = role,
                    Fingerprint = fingerprint.Trim().ToUpperInvariant(),
                    AddedAt = DateTimeOffset.UtcNow
                };
            }
            else if (method == "ssh")
            {
                var principal = request.Principal?.Trim() ?? string.Empty;
                sshPublicKey = request.SshPublicKey?.Trim() ?? string.Empty;
                if (principal.Length == 0)
                {
                    return Failure("principal_required");
                }

                if (!IsValidPrincipal(principal))
                {
                    return Failure("invalid_principal");
                }

                if (sshPublicKey.Length == 0)
                {
                    return Failure("ssh_key_required");
                }

                if (sshPublicKey.Length > MaxKeyLength)
                {
                    return Failure("ssh_key_too_large");
                }

                entry = new TrustEntry
                {
                    Name = name,
                    Method = AuthenticationMethod.Ssh,
                    Identity = "ssh:" + principal,
                    Role = role,
                    Fingerprint = string.IsNullOrWhiteSpace(request.Fingerprint)
                        ? null
                        : request.Fingerprint.Trim(),
                    AddedAt = DateTimeOffset.UtcNow
                };
            }
            else
            {
                return Failure("invalid_method");
            }

            var result = await _trust.AddAsync(entry, sshPublicKey, cancellationToken).ConfigureAwait(false);
            if (!result.Success)
            {
                return new TrustMutationResponse
                {
                    Success = false,
                    Version = _trust.Version,
                    Failure = result.Failure.ToString()
                };
            }

            // Return the stored entry: the trust store normalizes the identity, fills in a computed
            // SSH fingerprint and may normalize the role casing.
            var stored = _trust.Entries.FirstOrDefault(
                             candidate => candidate.Method == entry.Method &&
                                          string.Equals(candidate.Identity, entry.Identity, StringComparison.Ordinal))
                         ?? entry;
            return new TrustMutationResponse
            {
                Success = true,
                Version = _trust.Version,
                Entry = stored
            };
        }

        public async Task<TrustMutationResponse> RemoveAsync(
            TrustRemoveRequest request,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);

            var identity = request.Identity?.Trim() ?? string.Empty;
            if (identity.Length == 0)
            {
                return Failure("identity_required");
            }

            var method = request.Method?.Trim().ToLowerInvariant() switch
            {
                "ssh" => AuthenticationMethod.Ssh,
                "pgp" => AuthenticationMethod.OpenPgp,
                _ => (AuthenticationMethod?)null
            };
            if (method is null)
            {
                return Failure("invalid_method");
            }

            var result = await _trust.RemoveAsync(identity, method.Value, cancellationToken).ConfigureAwait(false);
            return result.Success
                ? new TrustMutationResponse
                {
                    Success = true,
                    Version = _trust.Version
                }
                : new TrustMutationResponse
                {
                    Success = false,
                    Version = _trust.Version,
                    Failure = result.Failure.ToString()
                };
        }

        private static bool IsValidPrincipal(string principal)
        {
            if (principal.Length > 128)
            {
                return false;
            }

            foreach (var c in principal)
            {
                if (!char.IsLetterOrDigit(c) && c is not ('_' or '.' or '@' or '+' or '-'))
                {
                    return false;
                }
            }

            return true;
        }

        private static TrustMutationResponse Failure(string code)
        {
            return new TrustMutationResponse
            {
                Success = false,
                Failure = code
            };
        }
    }
}
