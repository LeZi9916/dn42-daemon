using System.Security.Cryptography;

namespace Dn42Daemon.Security.Cryptography
{
    /// <summary>
    /// Parsing and normalization helpers for OpenPGP and OpenSSH fingerprint text.
    /// </summary>
    public static class FingerprintText
    {
        /// <summary>
        /// Normalizes an OpenPGP fingerprint to upper-case hexadecimal without spaces or a leading 0x.
        /// Accepts 40 (v4) and 64 (v5) hexadecimal characters.
        /// </summary>
        /// <param name="value">The OpenPGP fingerprint text to normalize.</param>
        /// <param name="normalized">Receives the normalized fingerprint when parsing succeeds.</param>
        /// <returns><see langword="true"/> when the input is a valid v4 or v5 fingerprint; otherwise, <see langword="false"/>.</returns>
        public static bool TryNormalizeOpenPgpFingerprint(string? value, out string normalized)
        {
            normalized = string.Empty;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var builder = new System.Text.StringBuilder(value.Length);
            foreach (var character in value)
            {
                if (character is ' ' or '\t')
                {
                    continue;
                }

                builder.Append(character);
            }

            var candidate = builder.ToString();
            if (candidate.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                candidate = candidate[2..];
            }

            if (candidate.Length is not (40 or 64))
            {
                return false;
            }

            foreach (var character in candidate)
            {
                if (!char.IsAsciiHexDigit(character))
                {
                    return false;
                }
            }

            normalized = candidate.ToUpperInvariant();
            return true;
        }

        /// <summary>
        /// Computes the OpenSSH SHA256 fingerprint of an authorized-keys style public key line.
        /// </summary>
        /// <param name="publicKeyLine">An authorized-keys style public key line.</param>
        /// <param name="fingerprint">Receives the OpenSSH SHA256 fingerprint when parsing succeeds.</param>
        /// <returns><see langword="true"/> when a fingerprint was computed; otherwise, <see langword="false"/>.</returns>
        public static bool TryComputeSshFingerprint(string? publicKeyLine, out string fingerprint)
        {
            fingerprint = string.Empty;
            if (string.IsNullOrWhiteSpace(publicKeyLine))
            {
                return false;
            }

            var fields = publicKeyLine.Split(
                (char[]?)null,
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (fields.Length < 2)
            {
                return false;
            }

            var keyType = fields[0];
            if (!keyType.StartsWith("ssh-", StringComparison.Ordinal) &&
                !keyType.StartsWith("ecdsa-", StringComparison.Ordinal) &&
                !keyType.StartsWith("sk-", StringComparison.Ordinal))
            {
                return false;
            }

            if (!TryDecodeOpenSshBase64(fields[1], out var blob))
            {
                return false;
            }

            var digest = SHA256.HashData(blob);
            fingerprint = "SHA256:" + Convert.ToBase64String(digest).TrimEnd('=');
            return true;
        }

        /// <summary>
        /// Finds the first SHA256 or MD5 fingerprint token in free-form tool output.
        /// </summary>
        /// <param name="text">The free-form tool output to scan.</param>
        /// <returns>The first SHA256 or MD5 fingerprint token, or <see langword="null"/> when none is found.</returns>
        public static string? ExtractSshFingerprint(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            foreach (var token in text.Split(
                (char[]?)null,
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (token.StartsWith("SHA256:", StringComparison.Ordinal) ||
                    token.StartsWith("MD5:", StringComparison.Ordinal))
                {
                    return token;
                }
            }

            return null;
        }

        /// <summary>
        /// Validates and trims an OpenSSH fingerprint ("SHA256:..." or "MD5:...").
        /// </summary>
        /// <param name="value">The OpenSSH fingerprint text to validate.</param>
        /// <param name="normalized">Receives the trimmed fingerprint when validation succeeds.</param>
        /// <returns><see langword="true"/> when the input is a valid fingerprint; otherwise, <see langword="false"/>.</returns>
        public static bool TryNormalizeSshFingerprint(string? value, out string normalized)
        {
            normalized = string.Empty;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var candidate = value.Trim();
            if (!candidate.StartsWith("SHA256:", StringComparison.Ordinal) &&
                !candidate.StartsWith("MD5:", StringComparison.Ordinal))
            {
                return false;
            }

            foreach (var character in candidate)
            {
                if (char.IsWhiteSpace(character) || char.IsControl(character))
                {
                    return false;
                }
            }

            normalized = candidate;
            return true;
        }

        /// <summary>
        /// Compares two fingerprint strings, ignoring surrounding whitespace and trailing base64 padding.
        /// </summary>
        /// <param name="left">The first fingerprint to compare.</param>
        /// <param name="right">The second fingerprint to compare.</param>
        /// <returns><see langword="true"/> when both fingerprints are present and equal after normalization.</returns>
        public static bool FingerprintsEqual(string? left, string? right)
        {
            if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
            {
                return false;
            }

            return string.Equals(
                left.Trim().TrimEnd('='),
                right.Trim().TrimEnd('='),
                StringComparison.Ordinal);
        }

        /// <param name="value">The base64url-encoded key blob.</param>
        /// <param name="blob">Receives the decoded bytes when decoding succeeds.</param>
        /// <returns><see langword="true"/> when the input decodes to a non-empty byte array.</returns>
        private static bool TryDecodeOpenSshBase64(string value, out byte[] blob)
        {
            blob = [];
            var normalized = value.Replace('-', '+').Replace('_', '/');
            normalized = (normalized.Length % 4) switch
            {
                0 => normalized,
                2 => normalized + "==",
                3 => normalized + "=",
                _ => string.Empty
            };

            if (normalized.Length == 0)
            {
                return false;
            }

            try
            {
                blob = Convert.FromBase64String(normalized);
                return blob.Length > 0;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
