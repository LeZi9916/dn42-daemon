using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Daemon.Configuration;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Connections.Features;
using Microsoft.AspNetCore.Http;
using System.Diagnostics.CodeAnalysis;

namespace Dn42Daemon.Daemon.Hosting;

/// <summary>
/// Identifies the Linux peer of a connection accepted by the local application socket.
/// </summary>
/// <param name="UserId">The UID reported by the kernel.</param>
public sealed record SshPeerUidFeature(uint UserId)
{
    /// <summary>
    /// Gets or sets the policy entry captured when the connection was admitted.
    /// </summary>
    internal SshPrincipal? Principal { get; set; }
}

/// <summary>
/// Identifies a locally authenticated SSH account and its role.
/// </summary>
/// <param name="UserId">The Linux UID assigned to the account.</param>
/// <param name="Account">The Linux account name.</param>
/// <param name="Role">The application role granted to the account.</param>
public sealed record SshPrincipal(uint UserId, string Account, TrustRole Role)
{
    /// <summary>
    /// Gets the actor value used in operation and audit records.
    /// </summary>
    public string Actor => "ssh:" + Account;
}

/// <summary>
/// Authorizes local SSH peers and invalidates live access when the role policy changes.
/// </summary>
public sealed class SshAccessPolicy
{
    /// <summary>
    /// Defines the per-principal connection ceiling.
    /// </summary>
    private const int MaxConnectionsPerPrincipal = 8;

    /// <summary>
    /// Serializes policy publication with admission of connections.
    /// </summary>
    private readonly object _gate = new();

    /// <summary>
    /// Resolves configured accounts against the node's account database when supplied.
    /// </summary>
    private readonly Func<string, uint?>? _resolveUser;

    /// <summary>
    /// Holds the connections admitted under their exact policy entries.
    /// </summary>
    private readonly Dictionary<ConnectionContext, SshPrincipal> _active = [];

    /// <summary>
    /// Holds the policy snapshot currently used for admission and authorization.
    /// </summary>
    private Dictionary<uint, SshPrincipal> _principals = [];

    /// <summary>
    /// Initializes an access policy from a validated set of local SSH accounts.
    /// </summary>
    /// <param name="options">The policy to install.</param>
    /// <param name="resolveUser">An optional resolver that checks configured account names against their UIDs.</param>
    /// <exception cref="InvalidDataException">The policy contains invalid, duplicate or mismatched entries.</exception>
    public SshAccessPolicy(SshAccessOptions options, Func<string, uint?>? resolveUser = null)
    {
        _resolveUser = resolveUser;
        Replace(options);
    }

    /// <summary>
    /// Checks the currently effective role of the connection's authenticated peer.
    /// </summary>
    /// <param name="context">The request context supplied by the socket transport.</param>
    /// <param name="principal">The current principal when access is granted.</param>
    /// <returns>Whether the kernel peer is granted access under the current policy.</returns>
    public bool TryAuthorize(HttpContext context, [NotNullWhen(true)] out SshPrincipal? principal)
    {
        principal = null;
        var peer = context.Features.Get<SshPeerUidFeature>();
        if (peer is null)
        {
            return false;
        }

        lock (_gate)
        {
            if (!_principals.TryGetValue(peer.UserId, out var current) ||
                (peer.Principal is not null && !ReferenceEquals(peer.Principal, current)))
            {
                return false;
            }

            principal = current;
            return true;
        }
    }

    /// <summary>
    /// Rechecks a previously authorized account immediately before queued work begins.
    /// </summary>
    /// <param name="principal">The principal captured when the request was authorized.</param>
    /// <param name="role">The minimum role required for the operation.</param>
    /// <returns>Whether the same grant remains current and provides the required role.</returns>
    public bool IsAuthorized(SshPrincipal principal, TrustRole role)
    {
        lock (_gate)
        {
            return _principals.TryGetValue(principal.UserId, out var current) &&
                   ReferenceEquals(principal, current) &&
                   (current.Role == role || (current.Role == TrustRole.Admin && role == TrustRole.ReadOnly));
        }
    }

    /// <summary>
    /// Returns a consistent summary of the effective application access policy.
    /// </summary>
    /// <returns>The configured principal and administrator counts.</returns>
    public (int Principals, int Administrators) GetCounts()
    {
        lock (_gate)
        {
            return (_principals.Count, _principals.Values.Count(principal => principal.Role == TrustRole.Admin));
        }
    }

    /// <summary>
    /// Validates a complete replacement policy, publishes it and closes connections whose grants changed.
    /// </summary>
    /// <param name="options">The entire replacement policy.</param>
    /// <exception cref="InvalidDataException">The replacement policy is invalid or refers to an unexpected system account.</exception>
    public void Replace(SshAccessOptions options)
    {
        DaemonConfigLoader.ValidateSshAccess(options);
        var replacement = new Dictionary<uint, SshPrincipal>();
        foreach (var entry in options.Principals)
        {
            if (_resolveUser is not null && _resolveUser(entry.Account) != entry.Uid)
            {
                throw new InvalidDataException($"SSH account '{entry.Account}' does not have the configured UID {entry.Uid}.");
            }

            var role = entry.Role == "Admin" ? TrustRole.Admin : TrustRole.ReadOnly;
            replacement.Add(entry.Uid, new SshPrincipal(entry.Uid, entry.Account, role));
        }

        List<ConnectionContext> revoked = [];
        lock (_gate)
        {
            foreach (var (uid, entry) in _principals)
            {
                if (replacement.GetValueOrDefault(uid) == entry)
                {
                    replacement[uid] = entry;
                }
            }

            _principals = replacement;
            foreach (var (connection, principal) in _active)
            {
                if (!ReferenceEquals(replacement.GetValueOrDefault(principal.UserId), principal))
                {
                    revoked.Add(connection);
                }
            }
        }

        foreach (var connection in revoked)
        {
            connection.Abort(new ConnectionAbortedException("SSH application access changed."));
        }
    }

    /// <summary>
    /// Admits an authorized Unix peer and binds its current grant to the connection for its lifetime.
    /// </summary>
    /// <param name="connection">The accepted Kestrel connection.</param>
    /// <param name="next">The next connection middleware.</param>
    /// <returns>A task that completes when the connection closes.</returns>
    internal async Task AcceptAsync(ConnectionContext connection, Func<Task> next)
    {
        var socket = connection.Features.Get<IConnectionSocketFeature>()?.Socket;
        if (socket is null || !LinuxLocalSecurity.TryGetPeerUserId(socket, out var uid) || !TryAdmit(connection, uid))
        {
            connection.Abort(new ConnectionAbortedException("SSH application access denied."));
            return;
        }

        try
        {
            await next().ConfigureAwait(false);
        }
        finally
        {
            lock (_gate)
            {
                _active.Remove(connection);
            }
        }
    }

    /// <summary>
    /// Associates a connection with the effective policy entry while reserving its admission slot.
    /// </summary>
    /// <param name="connection">The accepted connection.</param>
    /// <param name="uid">The kernel-reported peer UID.</param>
    /// <returns>Whether the connection is authorized and within its admission limit.</returns>
    private bool TryAdmit(ConnectionContext connection, uint uid)
    {
        lock (_gate)
        {
            if (!_principals.TryGetValue(uid, out var principal) ||
                _active.Values.Count(active => active.UserId == uid) >= MaxConnectionsPerPrincipal)
            {
                return false;
            }

            connection.Features.Set(new SshPeerUidFeature(uid) { Principal = principal });
            _active.Add(connection, principal);
            return true;
        }
    }
}
