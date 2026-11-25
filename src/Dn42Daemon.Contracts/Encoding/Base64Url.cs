namespace Dn42Daemon.Contracts.Encoding
{

    /// <summary>
    /// Provides Base64URL encoding and decoding helpers without padding.
    /// </summary>
    public static class Base64Url
    {
        /// <summary>
        /// Encodes a byte span as a Base64URL string without padding.
        /// </summary>
        /// <param name="data">The bytes to encode.</param>
        /// <returns>The Base64URL-encoded string.</returns>
        public static string Encode(ReadOnlySpan<byte> data)
        {
            return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        /// <summary>
        /// Decodes a Base64URL string back into bytes.
        /// </summary>
        /// <param name="value">The Base64URL string to decode.</param>
        /// <returns>The decoded bytes.</returns>
        /// <exception cref="ArgumentNullException">Thrown when value is null.</exception>
        /// <exception cref="FormatException">Thrown when value is not valid Base64URL.</exception>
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

        /// <summary>
        /// Attempts to decode a Base64URL string, returning false for malformed input instead of throwing a format error.
        /// </summary>
        /// <param name="value">The Base64URL string to decode.</param>
        /// <param name="result">When this method returns true, contains the decoded bytes; otherwise, null.</param>
        /// <returns>True if decoding succeeded; otherwise, false.</returns>
        /// <exception cref="ArgumentNullException">Thrown when value is null.</exception>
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
