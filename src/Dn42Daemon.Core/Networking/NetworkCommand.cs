namespace Dn42Daemon.Core.Networking
{
    public sealed class NetworkCommand
    {
        public const string IpExecutable = "ip";

        public string FileName { get; init; } = IpExecutable;

        public List<string> Arguments { get; init; } = [];

        public string Description { get; init; } = string.Empty;

        public bool BestEffort { get; init; }

        public static NetworkCommand Create(
            string fileName,
            IEnumerable<string> arguments,
            string description,
            bool bestEffort = false)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
            ArgumentNullException.ThrowIfNull(arguments);

            return new NetworkCommand
            {
                FileName = fileName,
                Arguments = [.. arguments],
                Description = description,
                BestEffort = bestEffort
            };
        }

        public static NetworkCommand Ip(IEnumerable<string> arguments, string description, bool bestEffort = false)
        {
            return Create(IpExecutable, arguments, description, bestEffort);
        }

        public string Display
        {
            get
            {
                return Arguments.Count == 0
                    ? FileName
                    : FileName + " " + string.Join(' ', Arguments);
            }
        }

        public override string ToString()
        {
            return Display;
        }
    }
}
