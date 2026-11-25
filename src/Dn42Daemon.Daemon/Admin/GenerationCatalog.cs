using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Apply;
using System.Globalization;

namespace Dn42Daemon.Daemon.Admin
{
    /// <summary>
    /// Projects stored generation snapshots into the metadata list the desktop client needs to pick a
    /// rollback target. Block and asset contents stay on the node; the client fetches them through
    /// <c>/v1/files</c> when the operator asks to inspect them.
    /// </summary>
    public static class GenerationCatalog
    {
        public const int DefaultLimit = 50;

        public const int MaxLimit = 200;

        public static IReadOnlyList<GenerationSummary> List(StateStore store, int limit)
        {
            ArgumentNullException.ThrowIfNull(store);

            var effective = Math.Clamp(limit <= 0 ? DefaultLimit : limit, 1, MaxLimit);
            return
            [
                .. store.ListGenerations()
                    .OrderByDescending(static record => record.Generation)
                    .Take(effective)
                    .Select(static record => new GenerationSummary
                    {
                        Generation = record.Generation,
                        GenerationId = record.GenerationId,
                        CreatedAt = record.CreatedAt,
                        Actor = record.Actor,
                        BirdConfHash = record.BirdConfHash,
                        BlockCount = record.Blocks.Count,
                        AssetCount = record.Assets.Count
                    })
            ];
        }

        /// <summary>
        /// Returns one stored generation or throws <c>generation_not_found</c> when the snapshot was
        /// pruned. Callers must map that code to 404.
        /// </summary>
        public static GenerationRecord Get(StateStore store, long generation)
        {
            ArgumentNullException.ThrowIfNull(store);
            return store.LoadGeneration(generation)
                   ?? throw new ApplyException(
                       "generation_not_found",
                       $"Generation {generation.ToString(CultureInfo.InvariantCulture)} was not found.");
        }
    }
}
