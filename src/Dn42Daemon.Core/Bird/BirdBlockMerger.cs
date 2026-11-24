using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;

namespace Dn42Daemon.Core.Bird
{
    public sealed class BirdMergeResult
    {
        public List<BirdBlockDescriptor> Blocks { get; init; } = [];

        public List<string> Warnings { get; init; } = [];
    }

    public static class BirdBlockMerger
    {
        public static BirdMergeResult Merge(
            IReadOnlyList<BirdBlockDescriptor> blocks,
            IReadOnlyList<string> disabledGlobalBlockIds)
        {
            ArgumentNullException.ThrowIfNull(blocks);
            ArgumentNullException.ThrowIfNull(disabledGlobalBlockIds);

            var warnings = new List<string>();
            var byId = new Dictionary<string, BirdBlockDescriptor>(StringComparer.Ordinal);
            foreach (var block in blocks)
            {
                if (!PathRules.IsValidBlockId(block.Id))
                {
                    throw new BirdConfigurationException($"Invalid Bird block id '{block.Id}'.");
                }

                if (!byId.TryAdd(block.Id, block))
                {
                    throw new BirdConfigurationException($"Duplicate Bird block id '{block.Id}'.");
                }

                if (block.Scope == BirdBlockScope.Global && block.ReplacesGlobalBlockId is not null)
                {
                    throw new BirdConfigurationException(
                        $"Global block '{block.Id}' cannot replace another block.");
                }

                if (block.Size < 0 || !ContentHash.IsValidSha256Hex(block.Sha256))
                {
                    throw new BirdConfigurationException($"Block '{block.Id}' has an invalid hash or size.");
                }
            }

            var disabled = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in disabledGlobalBlockIds)
            {
                if (!disabled.Add(id))
                {
                    warnings.Add($"Global block '{id}' is disabled more than once.");
                    continue;
                }

                if (!byId.TryGetValue(id, out var block) || block.Scope != BirdBlockScope.Global)
                {
                    throw new BirdConfigurationException($"Disabled global block '{id}' does not exist.");
                }
            }

            var replacedGlobalIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var block in blocks)
            {
                if (block.Scope != BirdBlockScope.Node || block.ReplacesGlobalBlockId is null)
                {
                    continue;
                }

                if (!byId.TryGetValue(block.ReplacesGlobalBlockId, out var replaced) ||
                    replaced.Scope != BirdBlockScope.Global)
                {
                    throw new BirdConfigurationException(
                        $"Node block '{block.Id}' replaces missing global block '{block.ReplacesGlobalBlockId}'.");
                }

                if (!block.Enabled)
                {
                    continue;
                }

                if (!replacedGlobalIds.Add(block.ReplacesGlobalBlockId))
                {
                    throw new BirdConfigurationException(
                        $"Multiple node blocks replace global block '{block.ReplacesGlobalBlockId}'.");
                }

                if (disabled.Contains(block.ReplacesGlobalBlockId))
                {
                    throw new BirdConfigurationException(
                        $"Global block '{block.ReplacesGlobalBlockId}' is both disabled and replaced.");
                }
            }

            var merged = new List<BirdBlockDescriptor>();
            foreach (var block in blocks)
            {
                if (!block.Enabled)
                {
                    continue;
                }

                if (block.Scope == BirdBlockScope.Global)
                {
                    if (disabled.Contains(block.Id) || replacedGlobalIds.Contains(block.Id))
                    {
                        continue;
                    }
                }

                merged.Add(block);
            }

            merged.Sort(static (left, right) =>
            {
                var order = left.Order.CompareTo(right.Order);
                if (order != 0)
                {
                    return order;
                }

                var scope = ScopeRank(left.Scope).CompareTo(ScopeRank(right.Scope));
                if (scope != 0)
                {
                    return scope;
                }

                return string.CompareOrdinal(left.Id, right.Id);
            });

            if (merged.Count == 0)
            {
                throw new BirdConfigurationException("No enabled Bird blocks remain after merging.");
            }

            foreach (var group in merged.GroupBy(static block => block.Order).Where(static group => group.Count() > 1))
            {
                warnings.Add($"Multiple Bird blocks share order {group.Key}: {string.Join(", ", group.Select(static block => block.Id))}.");
            }

            return new BirdMergeResult
            {
                Blocks = merged,
                Warnings = warnings
            };
        }

        private static int ScopeRank(BirdBlockScope scope)
        {
            return scope == BirdBlockScope.Global ? 0 : 1;
        }
    }
}
