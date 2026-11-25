using System.Text.Json.Serialization;

namespace Dn42Daemon.Core.Networking
{
    /// <summary>
    /// Represents the Ip address info entry.
    /// </summary>
    internal sealed class IpAddressInfoEntry
    {
        /// <summary>
        /// Gets or initializes the family.
        /// </summary>
        [JsonPropertyName("family")]
        public string? Family { get; init; }

        /// <summary>
        /// Gets or initializes the local.
        /// </summary>
        [JsonPropertyName("local")]
        public string? Local { get; init; }

        /// <summary>
        /// Gets or initializes the prefix length.
        /// </summary>
        [JsonPropertyName("prefixlen")]
        public int? PrefixLength { get; init; }

        /// <summary>
        /// Gets or initializes the scope.
        /// </summary>
        [JsonPropertyName("scope")]
        public string? Scope { get; init; }

        /// <summary>
        /// Gets or initializes the label.
        /// </summary>
        [JsonPropertyName("label")]
        public string? Label { get; init; }

        /// <summary>
        /// Gets or initializes the dynamic.
        /// </summary>
        [JsonPropertyName("dynamic")]
        public bool? Dynamic { get; init; }
    }

    /// <summary>
    /// Represents the Ip address show entry.
    /// </summary>
    internal sealed class IpAddressShowEntry
    {
        /// <summary>
        /// Gets or initializes the if name.
        /// </summary>
        [JsonPropertyName("ifname")]
        public string? IfName { get; init; }

        /// <summary>
        /// Gets or initializes the mtu.
        /// </summary>
        [JsonPropertyName("mtu")]
        public int? Mtu { get; init; }

        /// <summary>
        /// Gets or initializes the flags.
        /// </summary>
        [JsonPropertyName("flags")]
        public List<string>? Flags { get; init; }

        /// <summary>
        /// Gets or initializes the oper state.
        /// </summary>
        [JsonPropertyName("operstate")]
        public string? OperState { get; init; }

        /// <summary>
        /// Gets or initializes the link type.
        /// </summary>
        [JsonPropertyName("link_type")]
        public string? LinkType { get; init; }

        /// <summary>
        /// Gets or initializes the address info.
        /// </summary>
        [JsonPropertyName("addr_info")]
        public List<IpAddressInfoEntry>? AddressInfo { get; init; }
    }

    /// <summary>
    /// Represents the Ip link detail.
    /// </summary>
    internal sealed class IpLinkDetail
    {
        /// <summary>
        /// Gets or initializes the info kind.
        /// </summary>
        [JsonPropertyName("info_kind")]
        public string? InfoKind { get; init; }
    }

    /// <summary>
    /// Represents the Ip link show entry.
    /// </summary>
    internal sealed class IpLinkShowEntry
    {
        /// <summary>
        /// Gets or initializes the if name.
        /// </summary>
        [JsonPropertyName("ifname")]
        public string? IfName { get; init; }

        /// <summary>
        /// Gets or initializes the mtu.
        /// </summary>
        [JsonPropertyName("mtu")]
        public int? Mtu { get; init; }

        /// <summary>
        /// Gets or initializes the flags.
        /// </summary>
        [JsonPropertyName("flags")]
        public List<string>? Flags { get; init; }

        /// <summary>
        /// Gets or initializes the oper state.
        /// </summary>
        [JsonPropertyName("operstate")]
        public string? OperState { get; init; }

        /// <summary>
        /// Gets or initializes the link type.
        /// </summary>
        [JsonPropertyName("link_type")]
        public string? LinkType { get; init; }

        /// <summary>
        /// Gets or initializes the link info.
        /// </summary>
        [JsonPropertyName("linkinfo")]
        public IpLinkDetail? LinkInfo { get; init; }
    }
}
