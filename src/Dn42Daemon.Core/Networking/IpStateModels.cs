using System.Text.Json.Serialization;

namespace Dn42Daemon.Core.Networking
{
    internal sealed class IpAddressInfoEntry
    {
        [JsonPropertyName("family")]
        public string? Family { get; init; }

        [JsonPropertyName("local")]
        public string? Local { get; init; }

        [JsonPropertyName("prefixlen")]
        public int? PrefixLength { get; init; }

        [JsonPropertyName("scope")]
        public string? Scope { get; init; }

        [JsonPropertyName("label")]
        public string? Label { get; init; }

        [JsonPropertyName("dynamic")]
        public bool? Dynamic { get; init; }
    }

    internal sealed class IpAddressShowEntry
    {
        [JsonPropertyName("ifname")]
        public string? IfName { get; init; }

        [JsonPropertyName("mtu")]
        public int? Mtu { get; init; }

        [JsonPropertyName("flags")]
        public List<string>? Flags { get; init; }

        [JsonPropertyName("operstate")]
        public string? OperState { get; init; }

        [JsonPropertyName("link_type")]
        public string? LinkType { get; init; }

        [JsonPropertyName("addr_info")]
        public List<IpAddressInfoEntry>? AddressInfo { get; init; }
    }

    internal sealed class IpLinkDetail
    {
        [JsonPropertyName("info_kind")]
        public string? InfoKind { get; init; }
    }

    internal sealed class IpLinkShowEntry
    {
        [JsonPropertyName("ifname")]
        public string? IfName { get; init; }

        [JsonPropertyName("mtu")]
        public int? Mtu { get; init; }

        [JsonPropertyName("flags")]
        public List<string>? Flags { get; init; }

        [JsonPropertyName("operstate")]
        public string? OperState { get; init; }

        [JsonPropertyName("link_type")]
        public string? LinkType { get; init; }

        [JsonPropertyName("linkinfo")]
        public IpLinkDetail? LinkInfo { get; init; }
    }
}
