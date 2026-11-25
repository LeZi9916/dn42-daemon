using Dn42Daemon.Contracts.Models;
using System.Globalization;
using System.Text;

namespace Dn42Daemon.Core.Networking.Persistence;

/// <summary>
/// Describes one interface entry in the generated physical persistence hook.
/// </summary>
public sealed class NetworkHookEntry
{
    /// <summary>
    /// Gets or initializes the interface name.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Gets or initializes the optional MTU.
    /// </summary>
    public int? Mtu { get; init; }

    /// <summary>
    /// Gets the normalized owned addresses that the hook should add or replace.
    /// </summary>
    public List<string> Addresses { get; init; } = [];

    /// <summary>
    /// Gets or initializes the desired administrative state.
    /// </summary>
    public DesiredPresence DesiredState { get; init; } = DesiredPresence.Up;

    /// <summary>
    /// Gets or initializes a value indicating whether owned addresses should be applied.
    /// NetworkManager virtual interfaces set this to false because the connection profile
    /// already owns the addresses.
    /// </summary>
    public bool IncludeAddresses { get; init; } = true;
}

/// <summary>
/// Builds the POSIX shell hook that persists link settings the native backends cannot express,
/// such as additional addresses and MTU on physical interfaces.
/// </summary>
public static class NetworkHookScript
{
    /// <summary>
    /// Builds the hook script for the supplied entries.
    /// </summary>
    /// <param name="entries">Interfaces that the hook should manage.</param>
    /// <returns>The complete shell script.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="entries"/> is null.</exception>
    public static string Build(IReadOnlyList<NetworkHookEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var ordered = entries
            .OrderBy(static entry => entry.Name, StringComparer.Ordinal)
            .ToList();
        var builder = new StringBuilder();
        builder.Append("#!/bin/sh\n");
        builder.Append(NetworkPersistenceManagedHeader.Value).Append('\n');
        builder.Append("# Regenerated from the dn42-daemon desired state; do not edit by hand.\n");
        builder.Append("# Invoked by dn42-daemon-network-persist.service at boot and, when\n");
        builder.Append("# NetworkManager is active, by its dispatcher on interface up events.\n");
        builder.Append("set -u\n");
        builder.Append('\n');
        builder.Append("apply_interface() {\n");
        builder.Append("    [ -e \"/sys/class/net/$1\" ] || return 0\n");
        builder.Append("    case \"$1\" in\n");
        foreach (var entry in ordered)
        {
            builder.Append("        ").Append(entry.Name).Append(")\n");
            if (entry.Mtu is int mtu)
            {
                builder.Append("            ip link set dev \"$1\" mtu ")
                    .Append(mtu.ToString(CultureInfo.InvariantCulture))
                    .Append(" 2>/dev/null || true\n");
            }

            if (entry.IncludeAddresses)
            {
                foreach (var address in entry.Addresses)
                {
                    builder.Append("            ip addr replace ").Append(address)
                        .Append(" dev \"$1\"\n");
                }
            }

            if (entry.DesiredState == DesiredPresence.Down)
            {
                builder.Append("            ip link set dev \"$1\" down\n");
            }
            else
            {
                builder.Append("            ip link set dev \"$1\" up\n");
            }

            builder.Append("            ;;\n");
        }

        builder.Append("        *)\n");
        builder.Append("            ;;\n");
        builder.Append("    esac\n");
        builder.Append("}\n");
        builder.Append('\n');
        builder.Append("if [ \"$#\" -ge 2 ]; then\n");
        builder.Append("    [ \"$2\" = \"up\" ] || exit 0\n");
        builder.Append("    apply_interface \"$1\"\n");
        builder.Append("elif [ \"$#\" -eq 1 ]; then\n");
        builder.Append("    apply_interface \"$1\"\n");
        builder.Append("else\n");
        foreach (var entry in ordered)
        {
            builder.Append("    apply_interface \"").Append(entry.Name).Append("\"\n");
        }

        builder.Append("fi\n");
        builder.Append('\n');
        builder.Append("exit 0\n");
        return builder.ToString();
    }
}
