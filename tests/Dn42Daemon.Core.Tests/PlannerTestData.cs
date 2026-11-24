using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Planning;
using System.Text;

namespace Dn42Daemon.Core.Tests
{
    internal static class PlannerTestData
    {
        public const string NodeName = "cn1";

        public static BirdBlockDescriptor Block(
            string id,
            string content,
            IDictionary<string, byte[]> blobs,
            BirdBlockScope scope = BirdBlockScope.Node,
            int order = 10,
            bool enabled = true,
            string? replacesGlobalBlockId = null,
            BirdBlockKind kind = BirdBlockKind.Raw)
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            var hash = ContentHash.Sha256Hex(bytes);
            blobs[hash] = bytes;

            return new BirdBlockDescriptor
            {
                Id = id,
                Scope = scope,
                Kind = kind,
                Order = order,
                Enabled = enabled,
                ReplacesGlobalBlockId = replacesGlobalBlockId,
                Sha256 = hash,
                Size = bytes.LongLength
            };
        }

        public static BirdAssetDescriptor Asset(
            string id,
            string path,
            string content,
            IDictionary<string, byte[]> blobs)
        {
            var bytes = Encoding.UTF8.GetBytes(content);
            var hash = ContentHash.Sha256Hex(bytes);
            blobs[hash] = bytes;

            return new BirdAssetDescriptor
            {
                Id = id,
                Path = path,
                Sha256 = hash,
                Size = bytes.LongLength
            };
        }

        public static ApplyManifest Manifest(
            IEnumerable<BirdBlockDescriptor>? blocks = null,
            IEnumerable<BirdAssetDescriptor>? assets = null,
            DesiredResources? resources = null,
            IDictionary<string, byte[]>? blobs = null,
            IEnumerable<string>? disabledGlobalBlockIds = null,
            ManifestOptions? options = null,
            IReadOnlyDictionary<string, string>? secretValues = null,
            string nodeName = NodeName)
        {
            return new ApplyManifest
            {
                NodeName = nodeName,
                RequestId = "req-1",
                Bird = new BirdDesiredState
                {
                    Blocks = blocks?.ToList() ?? [],
                    Assets = assets?.ToList() ?? [],
                    DisabledGlobalBlockIds = disabledGlobalBlockIds?.ToList() ?? []
                },
                Resources = resources ?? new DesiredResources(),
                Blobs = blobs is null
                    ? []
                    : new Dictionary<string, byte[]>(blobs, StringComparer.Ordinal),
                SecretValues = secretValues is null
                    ? []
                    : new Dictionary<string, string>(secretValues, StringComparer.Ordinal),
                Options = options ?? new ManifestOptions()
            };
        }

        public static StateSnapshot State(
            IEnumerable<BirdBlockDescriptor>? blocks = null,
            IEnumerable<BirdAssetDescriptor>? assets = null,
            DesiredResources? resources = null,
            long generation = 1,
            string? generatedBirdConfHash = null)
        {
            return new StateSnapshot
            {
                NodeName = NodeName,
                CurrentGeneration = generation,
                CurrentGenerationId = $"gen-{generation}",
                Blocks = blocks?.ToList() ?? [],
                Assets = assets?.ToList() ?? [],
                Resources = resources ?? new DesiredResources(),
                GeneratedBirdConfHash = generatedBirdConfHash ?? string.Empty
            };
        }

        public static string GenerateBirdConfHash(
            IEnumerable<BirdBlockDescriptor> blocks,
            IEnumerable<BirdAssetDescriptor>? assets = null,
            IReadOnlyDictionary<string, byte[]>? blobs = null,
            IEnumerable<string>? disabledGlobalBlockIds = null)
        {
            var generated = BirdConfigGenerator.Generate(
                NodeName,
                DesiredStatePlanner.DefaultBirdRoot,
                DesiredStatePlanner.DefaultBirdConfigFile,
                blocks.ToList(),
                disabledGlobalBlockIds?.ToList() ?? [],
                assets?.ToList() ?? [],
                blobs ?? new Dictionary<string, byte[]>(StringComparer.Ordinal));

            return generated.BirdConfHash;
        }

        public static InterfaceDesired Interface(
            string id,
            string name,
            InterfaceKind kind = InterfaceKind.Dummy,
            DesiredPresence desiredState = DesiredPresence.Up,
            int? mtu = null,
            IEnumerable<InterfaceAddress>? addresses = null,
            bool autoStart = true,
            bool adoptExisting = false)
        {
            return new InterfaceDesired
            {
                Id = id,
                Name = name,
                Kind = kind,
                DesiredState = desiredState,
                Mtu = mtu,
                Addresses = addresses?.ToList() ?? [],
                AutoStart = autoStart,
                AdoptExisting = adoptExisting
            };
        }

        public static InterfaceAddress Address(string cidr, bool owned = true, string? scope = null, string? label = null)
        {
            return new InterfaceAddress
            {
                Cidr = cidr,
                Owned = owned,
                Scope = scope,
                Label = label
            };
        }

        public static TunnelDesired WireGuardTunnel(
            string id,
            string name,
            DesiredPresence desiredState = DesiredPresence.Up,
            int? mtu = null,
            IEnumerable<string>? addresses = null,
            WireGuardSettings? settings = null,
            bool adoptExisting = false)
        {
            return new TunnelDesired
            {
                Id = id,
                Name = name,
                Kind = TunnelKind.WireGuard,
                DesiredState = desiredState,
                Mtu = mtu,
                Addresses = addresses?.ToList() ?? [],
                WireGuard = settings,
                AdoptExisting = adoptExisting
            };
        }

        public static SecretDescriptor Secret(string id, string value, string? label = null)
        {
            return new SecretDescriptor
            {
                Id = id,
                Label = label ?? id,
                Sha256 = ContentHash.Sha256Hex(value)
            };
        }
    }
}
