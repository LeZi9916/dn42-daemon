using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;

namespace Dn42Daemon.Core.Planning;

/// <summary>
/// Input for <see cref="DesiredStatePlanner"/>. The desired block and asset lists are complete:
/// anything present in the current snapshot but absent from the manifest is planned for deletion.
/// </summary>
public sealed class PlannerContext
{
    /// <summary>Current applied state, or <see langword="null"/> when the node has never been applied.</summary>
    public StateSnapshot? Current { get; init; }

    /// <summary>The complete desired state.</summary>
    public required ApplyManifest Manifest { get; init; }

    /// <summary>
    /// Optional content resolver used when a referenced blob is not embedded in
    /// <see cref="ApplyManifest.Blobs"/>. Return <see langword="null"/> when the content is not
    /// available locally.
    /// </summary>
    public Func<string, byte[]?>? BlobResolver { get; init; }

    /// <summary>Optionally prepares the BIRD candidate as the daemon will install it.</summary>
    public Func<BirdGeneratedConfig, BirdGeneratedConfig>? PrepareBirdConfig { get; init; }

    /// <summary>Bird root used to resolve paths while assembling the configuration.</summary>
    public string BirdRoot { get; init; } = DesiredStatePlanner.DefaultBirdRoot;

    /// <summary>Generated Bird config file name (relative to <see cref="BirdRoot"/>).</summary>
    public string BirdConfigFile { get; init; } = DesiredStatePlanner.DefaultBirdConfigFile;

    /// <summary>
    /// Disabled global block ids recorded with the current generation, when known. The state snapshot
    /// does not carry them, so callers may supply them from the persisted generation record. When
    /// <see langword="null"/> the disabled set is not compared directly; the generated config hash
    /// still detects its effect.
    /// </summary>
    public IReadOnlyList<string>? CurrentDisabledGlobalBlockIds { get; init; }
}
