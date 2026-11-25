using Dn42Daemon.Contracts.Models;
using System.Collections.Generic;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Represents a selectable block Template option.
    /// </summary>
    public sealed class BlockTemplateOption
    {
        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        public required string Name { get; init; }

        /// <summary>
        /// Gets or sets the kind.
        /// </summary>
        public BirdBlockKind Kind { get; init; }

        /// <summary>
        /// Gets or sets the content.
        /// </summary>
        public required string Content { get; init; }

        /// <summary>
        /// Gets all available options.
        /// </summary>
        public static IReadOnlyList<BlockTemplateOption> All { get; } = new List<BlockTemplateOption>
        {
            new()
            {
                Name = "Defines（定义）",
                Kind = BirdBlockKind.Defines,
                Content =
                    "define MY_ASN = 4242420000;\n" +
                    "define MY_IPV4 = 172.20.0.1;\n" +
                    "define MY_IPV6 = fd00::1;\n"
            },
            new()
            {
                Name = "Protocol（协议）",
                Kind = BirdBlockKind.Protocol,
                Content =
                    "protocol static custom_static {\n" +
                    "    ipv4;\n" +
                    "    route 172.20.0.0/24 blackhole;\n" +
                    "}\n"
            },
            new()
            {
                Name = "Peer（邻居）",
                Kind = BirdBlockKind.Peer,
                Content =
                    "protocol bgp custom_peer {\n" +
                    "    local as MY_ASN;\n" +
                    "    neighbor 172.20.0.2 as 4242420000;\n" +
                    "    ipv4 {\n" +
                    "        import none;\n" +
                    "        export none;\n" +
                    "    };\n" +
                    "}\n"
            },
            new()
            {
                Name = "Raw（原始）",
                Kind = BirdBlockKind.Raw,
                Content = "# 自定义 Bird 配置块\n"
            }
        };
    }
}
