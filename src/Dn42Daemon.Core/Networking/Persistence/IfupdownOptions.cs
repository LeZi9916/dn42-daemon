namespace Dn42Daemon.Core.Networking.Persistence
{
    public sealed class IfupdownOptions
    {
        public string InterfacesDirectory { get; init; } = "/etc/network/interfaces.d";

        public string IfUpDownDirectory { get; init; } = "/etc/network/if-up.d";

        public string InterfacesFile { get; init; } = "/etc/network/interfaces";

        public string FilePrefix { get; init; } = "dn42-";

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
