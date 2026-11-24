using System.Collections.Generic;

namespace Dn42Daemon.Frontend.ViewModels
{
    public enum BlockScopeFilter
    {
        All,
        Node,
        Global
    }

    public sealed class ScopeFilterOption
    {
        private ScopeFilterOption(BlockScopeFilter value, string label)
        {
            Value = value;
            Label = label;
        }

        public BlockScopeFilter Value { get; }

        public string Label { get; }

        public static IReadOnlyList<ScopeFilterOption> Options { get; } = new List<ScopeFilterOption>
        {
            new(BlockScopeFilter.All, "显示全部"),
            new(BlockScopeFilter.Node, "仅显示节点"),
            new(BlockScopeFilter.Global, "仅显示全局")
        };

        public static ScopeFilterOption Default => Options[0];

        public bool Matches(bool isGlobal)
        {
            return Value switch
            {
                BlockScopeFilter.All => true,
                BlockScopeFilter.Node => !isGlobal,
                BlockScopeFilter.Global => isGlobal,
                _ => true
            };
        }

        public override string ToString()
        {
            return Label;
        }
    }
}
