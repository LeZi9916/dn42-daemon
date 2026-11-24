using Dn42Daemon.Contracts.Models;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed class NodeItemViewModel
    {
        public NodeItemViewModel(
            string name,
            NodeConfiguration configuration,
            NodeIdentity identity,
            int nodeBlockCount,
            int protocolCount,
            int globalBlockCount)
        {
            Name = name;
            Configuration = configuration;
            Identity = identity;
            NodeBlockCount = nodeBlockCount;
            ProtocolCount = protocolCount;
            GlobalBlockCount = globalBlockCount;
        }

        public string Name { get; }

        public NodeConfiguration Configuration { get; }

        public NodeIdentity Identity { get; }

        public int NodeBlockCount { get; }

        public int ProtocolCount { get; }

        public int GlobalBlockCount { get; }

        public string AsnLabel => Identity.InternalAsn == 0
            ? "—"
            : "AS" + Identity.InternalAsn.ToString(CultureInfo.InvariantCulture);

        public string Ipv4Label => ValueOrDash(Identity.OwnIpv4);

        public string Ipv6Label => ValueOrDash(Identity.OwnIpv6);

        public string InetIpv4Label => ValueOrDash(Identity.Inet.OwnIpv4);

        public string InetIpv6Label => ValueOrDash(Identity.Inet.OwnIpv6);

        public string InetMemberLabel => Identity.Inet.Member ? "是" : "否";

        public string NodeIdLabel => NumberOrDash(Identity.NodeId);

        public string RegionLabel => NumberOrDash(Identity.Region);

        public string CountryLabel => NumberOrDash(Identity.Country);

        public string MinBandwidthLabel => NumberOrDash(Identity.MinBandwidth);

        public string RouterIdLabel => ValueOrDash(Identity.RouterId);

        public string RouteOriginLabel => ValueOrDash(Identity.RouteOriginLargeCommunity);

        public string SourceLabel => Identity.Source == IdentitySource.File ? "id.conf 文件" : "表单";

        public string ExtraDefinesLabel => Identity.ExtraDefines.Count == 0
            ? "无"
            : Identity.ExtraDefines.Count.ToString(CultureInfo.InvariantCulture) + " 项";

        public string BlockSummary => $"节点块 {NodeBlockCount} · 协议 {ProtocolCount} · 全局块 {GlobalBlockCount}";

        private static string ValueOrDash(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? "—" : value;
        }

        private static string NumberOrDash(int value)
        {
            return value == 0 ? "—" : value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
