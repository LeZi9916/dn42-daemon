using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Core.Tunnels;

/// <summary>
/// Applies one kind of tunnel interface. Implementations are idempotent: applying the same desired
/// state twice produces the same live state. Secrets are only ever passed through temporary files,
/// never through process arguments.
/// </summary>
public interface ITunnelProvider
{
    /// <summary>
    /// Gets the tunnel kind handled by this provider.
    /// </summary>
    TunnelKind Kind { get; }

    /// <summary>Reads live state, or returns <see langword="null"/> when the interface does not exist.</summary>
    Task<TunnelLiveState?> ReadAsync(string name, CancellationToken cancellationToken = default);

    /// <summary>Verifies that an existing tunnel can be registered without modifying its live configuration.</summary>
    /// <param name="desired">The tunnel to compare with the live link.</param>
    /// <param name="resolveSecret">Resolves the key values the operation would install.</param>
    /// <param name="cancellationToken">Cancels live reads.</param>
    /// <returns>Whether the verified link and protocol settings match the declaration.</returns>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="TunnelConfigurationException">The target name is invalid.</exception>
    /// <exception cref="OperationCanceledException">A live read was canceled.</exception>
    Task<bool> MatchesForAdoptionAsync(TunnelDesired desired, Func<string, string?> resolveSecret,
        CancellationToken cancellationToken = default)
    {
        return Task.FromResult(false);
    }

    /// <summary>
    /// Applies the configuration.
    /// </summary>
    /// <param name="desired">The desired.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation and contains the result.</returns>
    Task<TunnelApplyResult> ApplyAsync(TunnelDesired desired, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes the type.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    Task DeleteAsync(string name, CancellationToken cancellationToken = default);
}
