using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Client-side validation for desired interfaces and tunnels. The daemon re-validates everything
    /// (and ultimately BIRD/`ip` do), but failing locally keeps bad resources out of the project file
    /// and out of the push manifest, where the error would otherwise surface after interfaces were
    /// already touched.
    /// </summary>
    public static class NetworkResourceValidator
    {
        /// <summary>
        /// Validates the interfaces.
        /// </summary>
        /// <param name="interfaces">The optional interfaces.</param>
        /// <returns>The collection of i Read Only List&lt;string&gt;.</returns>
        public static IReadOnlyList<string> ValidateInterfaces(IEnumerable<InterfaceDesired>? interfaces)
        {
            var problems = new List<string>();
            if (interfaces is null)
            {
                return problems;
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in interfaces)
            {
                if (!PathRules.IsValidBlockId(item.Id))
                {
                    problems.Add($"接口 ID“{item.Id}”无效：需以小写字母或数字开头，仅含小写字母、数字、点、下划线或连字符。");
                }
                else if (!ids.Add(item.Id))
                {
                    problems.Add($"接口 ID“{item.Id}”重复。");
                }

                if (!PathRules.IsValidInterfaceName(item.Name))
                {
                    problems.Add($"接口名“{item.Name}”无效：只允许字母、数字、_ . -，最长 15 个字符。");
                }
                else if (!names.Add(item.Name))
                {
                    problems.Add($"接口名“{item.Name}”重复。");
                }

                if (!NetworkRules.IsValidMtu(item.Mtu))
                {
                    problems.Add($"接口“{item.Name}”的 MTU 必须在 576-9216 之间。");
                }

                foreach (var address in item.Addresses)
                {
                    if (!NetworkRules.TryParseCidr(address.Cidr, out _))
                    {
                        problems.Add($"接口“{item.Name}”的地址“{address.Cidr}”不是有效的 CIDR。");
                    }
                }
            }

            return problems;
        }

        /// <summary>
        /// Validates the tunnels.
        /// </summary>
        /// <param name="tunnels">The optional tunnels.</param>
        /// <param name="interfaces">The optional interfaces.</param>
        /// <returns>The collection of i Read Only List&lt;string&gt;.</returns>
        public static IReadOnlyList<string> ValidateTunnels(
            IEnumerable<TunnelDesired>? tunnels,
            IEnumerable<InterfaceDesired>? interfaces = null)
        {
            var problems = new List<string>();
            if (tunnels is null)
            {
                return problems;
            }

            var linkNames = new HashSet<string>(StringComparer.Ordinal);
            if (interfaces is not null)
            {
                foreach (var item in interfaces)
                {
                    if (!string.IsNullOrWhiteSpace(item.Name))
                    {
                        linkNames.Add(item.Name);
                    }
                }
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var tunnel in tunnels)
            {
                if (!PathRules.IsValidBlockId(tunnel.Id))
                {
                    problems.Add($"隧道 ID“{tunnel.Id}”无效：需以小写字母或数字开头，仅含小写字母、数字、点、下划线或连字符。");
                }
                else if (!ids.Add(tunnel.Id))
                {
                    problems.Add($"隧道 ID“{tunnel.Id}”重复。");
                }

                if (!PathRules.IsValidInterfaceName(tunnel.Name))
                {
                    problems.Add($"隧道名“{tunnel.Name}”无效：只允许字母、数字、_ . -，最长 15 个字符。");
                }
                else if (!linkNames.Add(tunnel.Name))
                {
                    problems.Add($"链路名“{tunnel.Name}”与同节点的接口/隧道重名。");
                }

                if (!NetworkRules.IsValidMtu(tunnel.Mtu))
                {
                    problems.Add($"隧道“{tunnel.Name}”的 MTU 必须在 576-9216 之间。");
                }

                if (tunnel.UnderlayInterface is { Length: > 0 } underlay &&
                    !PathRules.IsValidInterfaceName(underlay))
                {
                    problems.Add($"隧道“{tunnel.Name}”的底层接口名“{underlay}”无效。");
                }

                foreach (var address in tunnel.Addresses)
                {
                    if (!NetworkRules.TryParseCidr(address, out _))
                    {
                        problems.Add($"隧道“{tunnel.Name}”的地址“{address}”不是有效的 CIDR。");
                    }
                }

                switch (tunnel.Kind)
                {
                    case TunnelKind.WireGuard:
                        ValidateWireGuard(tunnel, problems);
                        break;
                    case TunnelKind.Gre:
                        ValidateGre(tunnel, problems);
                        break;
                    case TunnelKind.IpIp:
                        ValidateIpIp(tunnel, problems);
                        break;
                    default:
                        problems.Add($"隧道“{tunnel.Name}”的类型未知。");
                        break;
                }
            }

            return problems;
        }

        /// <summary>
        /// Secret identifiers referenced by a node's tunnels (WireGuard private keys and preshared
        /// keys). The push manifest derives its secret descriptors from this set.
        /// </summary>
        public static IReadOnlyList<string> CollectSecretReferences(NodeConfiguration node)
        {
            ArgumentNullException.ThrowIfNull(node);

            var ids = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var tunnel in node.Tunnels)
            {
                var settings = tunnel.WireGuard;
                if (settings is null)
                {
                    continue;
                }

                if (settings.PrivateKeyRef is { Length: > 0 } privateKeyRef)
                {
                    ids.Add(privateKeyRef);
                }

                foreach (var peer in settings.Peers)
                {
                    if (peer.PresharedKeyRef is { Length: > 0 } presharedKeyRef)
                    {
                        ids.Add(presharedKeyRef);
                    }
                }
            }

            return [.. ids];
        }

        /// <summary>
        /// Validates the wire Guard.
        /// </summary>
        /// <param name="tunnel">The tunnel.</param>
        /// <param name="problems">The problems.</param>
        private static void ValidateWireGuard(TunnelDesired tunnel, List<string> problems)
        {
            var settings = tunnel.WireGuard;
            if (settings is null)
            {
                problems.Add($"WireGuard 隧道“{tunnel.Name}”缺少 WireGuard 设置。");
                return;
            }

            if (!NetworkRules.IsValidPort(settings.ListenPort))
            {
                problems.Add($"WireGuard 隧道“{tunnel.Name}”的监听端口必须在 1-65535 之间。");
            }

            if (string.IsNullOrWhiteSpace(settings.PrivateKeyRef))
            {
                problems.Add($"WireGuard 隧道“{tunnel.Name}”必须引用一个私钥（PrivateKeyRef）。");
            }
            else if (!PathRules.IsValidBlockId(settings.PrivateKeyRef))
            {
                problems.Add($"WireGuard 隧道“{tunnel.Name}”的私钥引用“{settings.PrivateKeyRef}”无效。");
            }

            var peers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var peer in settings.Peers)
            {
                if (!NetworkRules.IsValidWireGuardKey(peer.PublicKey))
                {
                    problems.Add($"WireGuard 隧道“{tunnel.Name}”存在无效的 peer 公钥。");
                }
                else if (!peers.Add(peer.PublicKey))
                {
                    problems.Add($"WireGuard 隧道“{tunnel.Name}”存在重复的 peer 公钥。");
                }

                if (peer.Endpoint is { Length: > 0 } endpoint &&
                    !NetworkRules.TryParseEndpoint(endpoint, out _, out _))
                {
                    problems.Add($"WireGuard 隧道“{tunnel.Name}”的 peer endpoint“{endpoint}”格式无效（应为 host:port）。");
                }

                if (peer.PresharedKeyRef is { Length: > 0 } presharedKeyRef &&
                    !PathRules.IsValidBlockId(presharedKeyRef))
                {
                    problems.Add($"WireGuard 隧道“{tunnel.Name}”的预共享密钥引用“{presharedKeyRef}”无效。");
                }

                if (peer.PersistentKeepalive is { } keepalive && keepalive is < 0 or > 65535)
                {
                    problems.Add($"WireGuard 隧道“{tunnel.Name}”的 persistent keepalive 必须在 0-65535 之间。");
                }

                foreach (var allowedIp in peer.AllowedIps)
                {
                    if (!NetworkRules.TryParseCidr(allowedIp, out _))
                    {
                        problems.Add($"WireGuard 隧道“{tunnel.Name}”的 allowed IP“{allowedIp}”不是有效的 CIDR。");
                    }
                }
            }
        }

        /// <summary>
        /// Validates the gre.
        /// </summary>
        /// <param name="tunnel">The tunnel.</param>
        /// <param name="problems">The problems.</param>
        private static void ValidateGre(TunnelDesired tunnel, List<string> problems)
        {
            var settings = tunnel.Gre;
            if (settings is null)
            {
                problems.Add($"GRE 隧道“{tunnel.Name}”缺少 GRE 设置。");
                return;
            }

            if (!NetworkRules.TryParseAddress(settings.Local, out _))
            {
                problems.Add($"GRE 隧道“{tunnel.Name}”的 Local 地址无效。");
            }

            if (!NetworkRules.TryParseAddress(settings.Remote, out _))
            {
                problems.Add($"GRE 隧道“{tunnel.Name}”的 Remote 地址无效。");
            }

            if (!NetworkRules.IsValidTtl(settings.Ttl))
            {
                problems.Add($"GRE 隧道“{tunnel.Name}”的 TTL 必须在 1-255 之间。");
            }
        }

        /// <summary>
        /// Validates the ip Ip.
        /// </summary>
        /// <param name="tunnel">The tunnel.</param>
        /// <param name="problems">The problems.</param>
        private static void ValidateIpIp(TunnelDesired tunnel, List<string> problems)
        {
            var settings = tunnel.IpIp;
            if (settings is null)
            {
                problems.Add($"IPIP 隧道“{tunnel.Name}”缺少 IPIP 设置。");
                return;
            }

            if (!NetworkRules.TryParseAddress(settings.Local, out _))
            {
                problems.Add($"IPIP 隧道“{tunnel.Name}”的 Local 地址无效。");
            }

            if (!NetworkRules.TryParseAddress(settings.Remote, out _))
            {
                problems.Add($"IPIP 隧道“{tunnel.Name}”的 Remote 地址无效。");
            }

            if (!NetworkRules.IsValidTtl(settings.Ttl))
            {
                problems.Add($"IPIP 隧道“{tunnel.Name}”的 TTL 必须在 1-255 之间。");
            }
        }
    }
}
