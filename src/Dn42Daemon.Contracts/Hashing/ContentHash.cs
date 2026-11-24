using System.Security.Cryptography;
using System.Text;

namespace Dn42Daemon.Contracts.Hashing
{

    public static class ContentHash
    {
        public static string Sha256Hex(ReadOnlySpan<byte> data)
        {
            return Convert.ToHexStringLower(SHA256.HashData(data));
        }

        public static string Sha256Hex(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            return Sha256Hex(System.Text.Encoding.UTF8.GetBytes(text));
        }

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
