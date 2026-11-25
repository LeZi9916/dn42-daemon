using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Planning;
using System.Text;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Provides the planner test data implementation used by tests.
    /// </summary>
    internal static class PlannerTestData
    {
        /// <summary>
        /// Defines the NodeName value used by tests.
        /// </summary>
        public const string NodeName = "cn1";

        /// <summary>
        /// Performs block.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="content">The content.</param>
        /// <param name="blobs">The blobs.</param>
        /// <param name="scope">The scope.</param>
        /// <param name="order">The order.</param>
        /// <param name="enabled">The enabled.</param>
        /// <param name="replacesGlobalBlockId">The replaces global block id.</param>
        /// <param name="kind">The kind.</param>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Performs asset.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="path">The path.</param>
        /// <param name="content">The content.</param>
        /// <param name="blobs">The blobs.</param>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Performs manifest.
        /// </summary>
        /// <param name="blocks">The blocks.</param>
        /// <param name="assets">The assets.</param>
        /// <param name="resources">The resources.</param>
        /// <param name="blobs">The blobs.</param>
        /// <param name="disabledGlobalBlockIds">The disabled global block ids.</param>
        /// <param name="options">The options.</param>
        /// <param name="secretValues">The secret values.</param>
        /// <param name="nodeName">The node name.</param>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Performs state.
        /// </summary>
        /// <param name="blocks">The blocks.</param>
        /// <param name="assets">The assets.</param>
        /// <param name="resources">The resources.</param>
        /// <param name="generation">The generation.</param>
        /// <param name="generatedBirdConfHash">The generated bird conf hash.</param>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Performs generate bird conf hash.
        /// </summary>
        /// <param name="blocks">The blocks.</param>
        /// <param name="assets">The assets.</param>
        /// <param name="blobs">The blobs.</param>
        /// <param name="disabledGlobalBlockIds">The disabled global block ids.</param>
        /// <returns>The resulting string.</returns>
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

        /// <summary>
        /// Performs interface.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="name">The name.</param>
        /// <param name="kind">The kind.</param>
        /// <param name="desiredState">The desired state.</param>
        /// <param name="mtu">The mtu.</param>
        /// <param name="addresses">The addresses.</param>
        /// <param name="autoStart">The auto start.</param>
        /// <param name="adoptExisting">The adopt existing.</param>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Performs address.
        /// </summary>
        /// <param name="cidr">The cidr.</param>
        /// <param name="owned">The owned.</param>
        /// <param name="scope">The scope.</param>
        /// <param name="label">The label.</param>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Performs wire guard tunnel.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="name">The name.</param>
        /// <param name="desiredState">The desired state.</param>
        /// <param name="mtu">The mtu.</param>
        /// <param name="addresses">The addresses.</param>
        /// <param name="settings">The settings.</param>
        /// <param name="adoptExisting">The adopt existing.</param>
        /// <returns>The computed result.</returns>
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

        /// <summary>
        /// Performs secret.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="value">The value.</param>
        /// <param name="label">The label.</param>
        /// <returns>The computed result.</returns>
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
