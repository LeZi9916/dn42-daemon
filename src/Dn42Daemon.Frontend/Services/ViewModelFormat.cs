using System.Globalization;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Presentation-only formatting shared by the view models. Keeping it in one place avoids the
    /// slightly-different byte/id/time formatting each page used to grow on its own.
    /// </summary>
    public static class ViewModelFormat
    {
        public const string Dash = "—";

        public static string Bytes(long bytes)
        {
            if (bytes < 0)
            {
                return Dash;
            }

            if (bytes < 1024)
            {
                return bytes.ToString(CultureInfo.InvariantCulture) + " B";
            }

            if (bytes < 1024 * 1024)
            {
                return (bytes / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
            }

            if (bytes < 1024L * 1024L * 1024L)
            {
                return (bytes / (1024d * 1024d)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
            }

            return (bytes / (1024d * 1024d * 1024d)).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
        }

        public static string ShortHash(string? hash, int length = 12)
        {
            if (string.IsNullOrWhiteSpace(hash))
            {
                return Dash;
            }

            return hash.Length <= length ? hash : hash[..length];
        }

        public static string ShortId(string? id, int length = 10)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return Dash;
            }

            return id.Length <= length ? id : id[..length];
        }

        public static string TimeOrDash(DateTimeOffset? value, string format = "yyyy-MM-dd HH:mm:ss")
        {
            return value is null ? Dash : value.Value.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);
        }

        public static string Time(DateTimeOffset value, string format = "yyyy-MM-dd HH:mm:ss")
        {
            return value.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Compact "how long ago" label used by reconcile/handshake columns. Falls back to the exact
        /// timestamp when the value is in the future or older than a day.
        /// </summary>
        public static string Ago(DateTimeOffset? value)
        {
            if (value is null)
            {
                return Dash;
            }

            var delta = DateTimeOffset.UtcNow - value.Value.ToUniversalTime();
            if (delta < TimeSpan.Zero || delta.TotalDays >= 1)
            {
                return TimeOrDash(value);
            }

            if (delta.TotalMinutes < 1)
            {
                return "刚刚";
            }

            if (delta.TotalHours < 1)
            {
                return ((int)delta.TotalMinutes).ToString(CultureInfo.InvariantCulture) + " 分钟前";
            }

            return ((int)delta.TotalHours).ToString(CultureInfo.InvariantCulture) + " 小时前";
        }

        public static string JoinOrDash(IEnumerable<string>? values, string separator = ", ")
        {
            if (values is null)
            {
                return Dash;
            }

            var text = string.Join(separator, values.Where(static value => !string.IsNullOrWhiteSpace(value)));
            return string.IsNullOrWhiteSpace(text) ? Dash : text;
        }
    }
}
