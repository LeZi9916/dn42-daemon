namespace Dn42Daemon.Contracts.Encoding
{

    public static class Base64Url
    {
        public static string Encode(ReadOnlySpan<byte> data)
        {
            return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        public static byte[] Decode(string value)
        {
            ArgumentNullException.ThrowIfNull(value);

            var padded = value.Replace('-', '+').Replace('_', '/');
            return (padded.Length % 4) switch
            {
                0 => Convert.FromBase64String(padded),
                2 => Convert.FromBase64String(padded + "=="),
                3 => Convert.FromBase64String(padded + "="),
                _ => throw new FormatException("Invalid base64url length.")
            };
        }

        public static bool TryDecode(string value, out byte[]? result)
        {
            try
            {
                result = Decode(value);
                return true;
            }
            catch (FormatException)
            {
                result = null;
                return false;
            }
        }
    }
}
