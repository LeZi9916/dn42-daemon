using System.Collections.Generic;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Defines the supported block Scope Filter values.
    /// </summary>
    public enum BlockScopeFilter
    {
        /// <summary>
        /// Represents the all value.
        /// </summary>
        All,
        /// <summary>
        /// Represents the node value.
        /// </summary>
        Node,
        /// <summary>
        /// Represents the global value.
        /// </summary>
        Global
    }

    /// <summary>
    /// Represents a selectable scope Filter option.
    /// </summary>
    public sealed class ScopeFilterOption
    {
        /// <summary>
        /// Initializes a new instance of the ScopeFilterOption class.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <param name="label">The label.</param>
        private ScopeFilterOption(BlockScopeFilter value, string label)
        {
            Value = value;
            Label = label;
        }

        /// <summary>
        /// Gets the underlying value represented by this option.
        /// </summary>
        public BlockScopeFilter Value { get; }

        /// <summary>
        /// Gets the display label for this option.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Gets or sets the options.
        /// </summary>
        public static IReadOnlyList<ScopeFilterOption> Options { get; } = new List<ScopeFilterOption>
        {
            new(BlockScopeFilter.All, "显示全部"),
            new(BlockScopeFilter.Node, "仅显示节点"),
            new(BlockScopeFilter.Global, "仅显示全局")
        };

        /// <summary>
        /// Gets or sets the default.
        /// </summary>
        public static ScopeFilterOption Default => Options[0];

        /// <summary>
        /// Performs matches.
        /// </summary>
        /// <param name="isGlobal">Whether is Global should be applied.</param>
        /// <returns>`true` if the operation succeeds; otherwise, `false`.</returns>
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

        /// <summary>
        /// Returns a string representation of the current object.
        /// </summary>
        /// <returns>A string representation of the current object.</returns>
        public override string ToString()
        {
            return Label;
        }
    }
}
