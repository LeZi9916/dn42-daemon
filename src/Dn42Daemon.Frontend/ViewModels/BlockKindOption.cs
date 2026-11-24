using Dn42Daemon.Contracts.Models;
using System.Collections.Generic;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed class BlockKindOption
    {
        private BlockKindOption(BirdBlockKind value, string label)
        {
            Value = value;
            Label = label;
        }

        public BirdBlockKind Value { get; }

        public string Label { get; }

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

        public static string GetLabel(BirdBlockKind value)
        {
            return Find(value).Label;
        }

        public override string ToString()
        {
            return Label;
        }
    }
}
