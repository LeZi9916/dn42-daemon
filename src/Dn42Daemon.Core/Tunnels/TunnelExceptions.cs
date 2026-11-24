using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Process;
using System.Globalization;

namespace Dn42Daemon.Core.Tunnels
{
    /// <summary>The desired tunnel state is invalid and cannot be applied.</summary>
    public sealed class TunnelConfigurationException : Exception
    {
        public TunnelConfigurationException(string message)
            : base(message)
        {
        }

        public TunnelConfigurationException(string message, Exception innerException)
            : base(message, innerException)
        {
        }
    }

    /// <summary>An existing interface is not of the expected kind and cannot be managed safely.</summary>
    public sealed class TunnelConflictException : Exception
    {
        public TunnelConflictException(string interfaceName, TunnelKind expectedKind, TunnelKind? existingKind)
            : base(BuildMessage(interfaceName, expectedKind, existingKind))
        {
            InterfaceName = interfaceName;
            ExpectedKind = expectedKind;
            ExistingKind = existingKind;
        }

        public string InterfaceName { get; }

        public TunnelKind ExpectedKind { get; }

        public TunnelKind? ExistingKind { get; }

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
        public TunnelCommandException(string fileName, IReadOnlyList<string> arguments, ProcessResult result)
            : base(BuildMessage(fileName, arguments, result))
        {
            FileName = fileName;
            Arguments = arguments;
            ExitCode = result.ExitCode;
            StandardError = result.StandardError;
            TimedOut = result.TimedOut;
        }

        public string FileName { get; }

        public IReadOnlyList<string> Arguments { get; }

        public int ExitCode { get; }

        public string StandardError { get; }

        public bool TimedOut { get; }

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
