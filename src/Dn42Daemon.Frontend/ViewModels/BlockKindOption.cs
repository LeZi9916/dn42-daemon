using Dn42Daemon.Contracts.Models;
using System.Collections.Generic;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Represents a selectable block Kind option.
    /// </summary>
    public sealed class BlockKindOption
    {
        /// <summary>
        /// Initializes a new instance of the BlockKindOption class.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <param name="label">The label.</param>
        private BlockKindOption(BirdBlockKind value, string label)
        {
            Value = value;
            Label = label;
        }

        /// <summary>
        /// Gets the underlying value represented by this option.
        /// </summary>
        public BirdBlockKind Value { get; }

        /// <summary>
        /// Gets the display label for this option.
        /// </summary>
        public string Label { get; }

        /// <summary>
        /// Gets all available options.
        /// </summary>
        public static IReadOnlyList<BlockKindOption> All { get; } = new List<BlockKindOption>
        {
            new(BirdBlockKind.Defines, "定义 Defines"),
            new(BirdBlockKind.Tables, "路由表 Tables"),
            new(BirdBlockKind.Functions, "函数 Functions"),
            new(BirdBlockKind.Filters, "过滤器 Filters"),
            new(BirdBlockKind.Template, "模板 Template"),
            new(BirdBlockKind.Protocol, "协议 Protocol"),
            new(BirdBlockKind.Peer, "邻居 Peer"),
            new(BirdBlockKind.Raw, "原始 Raw")
        };

        /// <summary>
        /// Finds the the value.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>The resulting block Kind Option.</returns>
        public static BlockKindOption Find(BirdBlockKind value)
        {
            foreach (var option in All)
            {
                if (option.Value == value)
                {
                    return option;
                }
            }

            return All[0];
        }

        /// <summary>
        /// Gets the label.
        /// </summary>
        /// <param name="value">The value to assign.</param>
        /// <returns>The resulting string.</returns>
        public static string GetLabel(BirdBlockKind value)
        {
            return Find(value).Label;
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
