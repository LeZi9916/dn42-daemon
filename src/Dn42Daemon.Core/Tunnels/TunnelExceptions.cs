using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Process;
using System.Globalization;

namespace Dn42Daemon.Core.Tunnels
{
    /// <summary>The desired tunnel state is invalid and cannot be applied.</summary>
    public sealed class TunnelConfigurationException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the TunnelConfigurationException class.
        /// </summary>
        /// <param name="message">The message.</param>
        public TunnelConfigurationException(string message)
            : base(message)
        {
        }

        /// <summary>
        /// Initializes a new instance of the TunnelConfigurationException class.
        /// </summary>
        /// <param name="message">The message.</param>
        /// <param name="innerException">The inner exception.</param>
        public TunnelConfigurationException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    /// <summary>An existing interface is not of the expected kind and cannot be managed safely.</summary>
    public sealed class TunnelConflictException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the TunnelConflictException class.
        /// </summary>
        /// <param name="interfaceName">The interface name.</param>
        /// <param name="expectedKind">The expected kind.</param>
        /// <param name="existingKind">The existing kind.</param>
        public TunnelConflictException(string interfaceName, TunnelKind expectedKind, TunnelKind? existingKind)
            : base(BuildMessage(interfaceName, expectedKind, existingKind))
        {
            InterfaceName = interfaceName;
            ExpectedKind = expectedKind;
            ExistingKind = existingKind;
        }

        /// <summary>
        /// Gets the interface name.
        /// </summary>
        public string InterfaceName { get; }

        /// <summary>
        /// Gets the expected kind.
        /// </summary>
        public TunnelKind ExpectedKind { get; }

        /// <summary>
        /// Gets the existing kind.
        /// </summary>
        public TunnelKind? ExistingKind { get; }

        /// <summary>
        /// Builds the message.
        /// </summary>
        /// <param name="interfaceName">The interface name.</param>
        /// <param name="expectedKind">The expected kind.</param>
        /// <param name="existingKind">The existing kind.</param>
        /// <returns>The resulting string.</returns>
        private static string BuildMessage(string interfaceName, TunnelKind expectedKind, TunnelKind? existingKind)
        {
            var existing = existingKind is { } kind
                ? kind.ToString()
                : "an unmanaged device";
            return string.Concat(
                "Interface '",
                interfaceName,
                "' already exists as ",
                existing,
                " and cannot be managed as a ",
                expectedKind.ToString(),
                " tunnel. Enable adoptExisting to replace it, or remove the interface manually.");
        }
    }

    /// <summary>An <c>ip</c> or <c>wg</c> command failed.</summary>
    public sealed class TunnelCommandException : Exception
    {
        /// <summary>
        /// Initializes a new instance of the TunnelCommandException class.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="result">The result.</param>
        public TunnelCommandException(string fileName, IReadOnlyList<string> arguments, ProcessResult result)
            : base(BuildMessage(fileName, arguments, result))
        {
            FileName = fileName;
            Arguments = arguments;
            ExitCode = result.ExitCode;
            StandardError = result.StandardError;
            TimedOut = result.TimedOut;
        }

        /// <summary>
        /// Gets the file name.
        /// </summary>
        public string FileName { get; }

        /// <summary>
        /// Gets the arguments.
        /// </summary>
        public IReadOnlyList<string> Arguments { get; }

        /// <summary>
        /// Gets the exit code.
        /// </summary>
        public int ExitCode { get; }

        /// <summary>
        /// Gets the standard error.
        /// </summary>
        public string StandardError { get; }

        /// <summary>
        /// Gets the timed out.
        /// </summary>
        public bool TimedOut { get; }

        /// <summary>
        /// Builds the message.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="result">The result.</param>
        /// <returns>The resulting string.</returns>
        private static string BuildMessage(string fileName, IReadOnlyList<string> arguments, ProcessResult result)
        {
            var command = string.Concat(fileName, " ", string.Join(" ", arguments ?? []));
            if (result.TimedOut)
            {
                return string.Concat("Command timed out: ", command);
            }

            var error = (result.StandardError ?? string.Empty).Trim();
            if (error.Length > 512)
            {
                error = error[..512];
            }

            return string.Concat(
                "Command failed with exit code ",
                result.ExitCode.ToString(CultureInfo.InvariantCulture),
                ": ",
                command,
                error.Length == 0 ? string.Empty : string.Concat(" (", error, ")"));
        }
    }
}
