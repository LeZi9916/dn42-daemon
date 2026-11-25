using System.Security.Cryptography;
using System.Text;

namespace Dn42Daemon.Contracts.Hashing
{

    /// <summary>
    /// Provides SHA-256 hashing helpers used for content addressing.
    /// </summary>
    public static class ContentHash
    {
        /// <summary>
        /// Computes the lowercase hexadecimal SHA-256 hash of a byte span.
        /// </summary>
        /// <param name="data">The bytes to hash.</param>
        /// <returns>The lowercase hexadecimal SHA-256 hash of the bytes.</returns>
        public static string Sha256Hex(ReadOnlySpan<byte> data)
        {
            return Convert.ToHexStringLower(SHA256.HashData(data));
        }

        /// <summary>
        /// Computes the lowercase hexadecimal SHA-256 hash of a UTF-8 string.
        /// </summary>
        /// <param name="text">The text to hash.</param>
        /// <returns>The lowercase hexadecimal SHA-256 hash of the text.</returns>
        /// <exception cref="ArgumentNullException">Thrown when text is null.</exception>
        public static string Sha256Hex(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            return Sha256Hex(System.Text.Encoding.UTF8.GetBytes(text));
        }

        /// <summary>
        /// Checks whether a string is a 64-character lowercase hexadecimal SHA-256 hash.
        /// </summary>
        /// <param name="value">The string to validate.</param>
        /// <returns>True if the string is a valid lowercase hexadecimal SHA-256 hash; otherwise, false.</returns>
        public static bool IsValidSha256Hex(string value)
        {
            if (value.Length != 64)
            {
                return false;
            }

            foreach (var c in value)
            {
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
