namespace Dn42Daemon.Core.Networking.Persistence
{
    /// <summary>
    /// Defines the contract for ifupdown options.
    /// </summary>
    public sealed class IfupdownOptions
    {
        /// <summary>
        /// Gets or initializes the interfaces directory.
        /// </summary>
        public string InterfacesDirectory { get; init; } = "/etc/network/interfaces.d";

        /// <summary>
        /// Gets or initializes the if up down directory.
        /// </summary>
        public string IfUpDownDirectory { get; init; } = "/etc/network/if-up.d";

        /// <summary>
        /// Gets or initializes the interfaces file.
        /// </summary>
        public string InterfacesFile { get; init; } = "/etc/network/interfaces";

        /// <summary>
        /// Gets or initializes the file prefix.
        /// </summary>
        public string FilePrefix { get; init; } = "dn42-";

        /// <summary>
        /// Gets or initializes the extras file name.
        /// </summary>
        public string ExtrasFileName { get; init; } = "dn42-extras";

        /// <summary>
        /// Validate generated shell scripts with <c>sh -n</c> before they are moved into place.
        /// </summary>
        public bool ValidateScripts { get; init; } = true;

        /// <summary>
        /// Validate generated interface stanzas with <c>ifup --no-act</c> when the tool is available.
        /// </summary>
        public bool ValidateWithIfup { get; init; } = true;
    }
}
