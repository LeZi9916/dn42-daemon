namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Represents the Network command.
    /// </summary>
    public sealed class NetworkCommand
    {
        /// <summary>
        /// Defines the ip executable constant.
        /// </summary>
        public const string IpExecutable = "ip";

        /// <summary>
        /// Gets or initializes the file name.
        /// </summary>
        public string FileName { get; init; } = IpExecutable;

        /// <summary>
        /// Gets or initializes the arguments.
        /// </summary>
        public List<string> Arguments { get; init; } = [];

        /// <summary>
        /// Gets or initializes the description.
        /// </summary>
        public string Description { get; init; } = string.Empty;

        /// <summary>
        /// Gets or initializes the best effort.
        /// </summary>
        public bool BestEffort { get; init; }

        /// <summary>
        /// Creates a new network command.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="description">The description.</param>
        /// <param name="bestEffort">The best effort.</param>
        /// <returns>The result of the operation.</returns>
        /// <exception cref="ArgumentException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
        /// <exception cref="ArgumentNullException">Thrown when the operation cannot be completed with the supplied arguments or state.</exception>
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

        /// <summary>
        /// Performs the ip operation.
        /// </summary>
        /// <param name="arguments">The arguments.</param>
        /// <param name="description">The description.</param>
        /// <param name="bestEffort">The best effort.</param>
        /// <returns>The result of the operation.</returns>
        public static NetworkCommand Ip(IEnumerable<string> arguments, string description, bool bestEffort = false)
        {
            return Create(IpExecutable, arguments, description, bestEffort);
        }

        /// <summary>
        /// Gets the human-readable representation of the command.
        /// </summary>
        public string Display
        {
            get
            {
                return Arguments.Count == 0
                    ? FileName
                    : FileName + " " + string.Join(' ', Arguments);
            }
        }

        /// <summary>
        /// Returns the display string.
        /// </summary>
        /// <returns>The resulting string.</returns>
        public override string ToString()
        {
            return Display;
        }
    }
}
