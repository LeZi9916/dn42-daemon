using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Planning;
using System.Text;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Contains unit tests for planner.
    /// </summary>
    public sealed class PlannerTests
    {
        /// <summary>
        /// No op plan reports no changes.
        /// </summary>
        [Fact]
        public void NoOpPlanReportsNoChanges()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var blocks = new[] { PlannerTestData.Block("node.id", "router id 172.20.0.1;\n", blobs) };
            var hash = PlannerTestData.GenerateBirdConfHash(blocks, blobs: blobs);
            var current = PlannerTestData.State(blocks, generation: 4, generatedBirdConfHash: hash);
            var manifest = PlannerTestData.Manifest(blocks, blobs: blobs);

            var result = DesiredStatePlanner.Plan(current, manifest);

            Assert.False(result.Changed);
            Assert.Empty(result.Operations);
            Assert.Empty(result.Warnings);
            Assert.False(result.RequiresConfirmation);
            Assert.False(result.BirdConfChanged);
            Assert.Equal(0, result.BlocksChanged);
            Assert.Equal(0L, result.EstimatedBytes);
            Assert.Equal(4L, result.BaseGeneration);
            Assert.Equal(hash, result.GeneratedBirdConfHash);
        }

        /// <summary>
        /// Block order only change updates blocks and regenerates config.
        /// </summary>
        [Fact]
        public void BlockOrderOnlyChangeUpdatesBlocksAndRegeneratesConfig()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var globalBlock = PlannerTestData.Block(
                "global.defines",
                "define DN42_ASN = 4242420000;\n",
                blobs,
                BirdBlockScope.Global,
                order: 10);
            var nodeBlock = PlannerTestData.Block("node.id", "router id 172.20.0.1;\n", blobs, order: 20);
            var current = PlannerTestData.State([globalBlock, nodeBlock], generatedBirdConfHash: "stale");

            var reorderedGlobal = PlannerTestData.Block(
                "global.defines",
                "define DN42_ASN = 4242420000;\n",
                blobs,
                BirdBlockScope.Global,
                order: 30);
            var reorderedNode = PlannerTestData.Block("node.id", "router id 172.20.0.1;\n", blobs, order: 40);
            var manifest = PlannerTestData.Manifest([reorderedGlobal, reorderedNode], blobs: blobs);

            var result = DesiredStatePlanner.Plan(current, manifest);

            Assert.True(result.Changed);
            Assert.True(result.BirdConfChanged);
            Assert.False(result.RequiresConfirmation);
            Assert.Equal(2, result.BlocksChanged);
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.BlockUpdate && operation.Target == "global.defines");
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.BirdConfUpdate && operation.Target == "bird.conf");
            Assert.NotEqual("stale", result.GeneratedBirdConfHash);
        }

        /// <summary>
        /// Block content change updates block.
        /// </summary>
        [Fact]
        public void BlockContentChangeUpdatesBlock()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var before = PlannerTestData.Block("node.id", "router id 172.20.0.1;\n", blobs);
            var current = PlannerTestData.State([before], generatedBirdConfHash: "stale");

            var after = PlannerTestData.Block("node.id", "router id 172.20.0.2;\n", blobs);
            var manifest = PlannerTestData.Manifest([after], blobs: blobs);

            var result = DesiredStatePlanner.Plan(current, manifest);

            Assert.True(result.Changed);
            Assert.True(result.BirdConfChanged);
            Assert.Equal(1, result.BlocksChanged);
            var operation = Assert.Single(result.Operations, static item => item.Kind == PlanOperationKind.BlockUpdate);
            Assert.Equal("node.id", operation.Target);
            Assert.False(operation.Destructive);
        }

        /// <summary>
        /// Removed block is deleted destructively.
        /// </summary>
        [Fact]
        public void RemovedBlockIsDeletedDestructively()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var kept = PlannerTestData.Block("node.id", "router id 172.20.0.1;\n", blobs);
            var removed = PlannerTestData.Block("node.peers", "protocol static peer {}\n", blobs, order: 20);
            var current = PlannerTestData.State(
                [kept, removed],
                generatedBirdConfHash: PlannerTestData.GenerateBirdConfHash([kept, removed], blobs: blobs));

            var manifest = PlannerTestData.Manifest([kept], blobs: blobs);

            var result = DesiredStatePlanner.Plan(current, manifest);

            Assert.True(result.Changed);
            Assert.Equal(1, result.BlocksChanged);
            var operation = Assert.Single(result.Operations, static item => item.Kind == PlanOperationKind.BlockDelete);
            Assert.Equal("node.peers", operation.Target);
            Assert.True(operation.Destructive);
            Assert.Contains(result.Warnings, static warning => warning.StartsWith("Destructive operation:", StringComparison.Ordinal));
            Assert.Contains(
                result.Warnings,
                static warning => warning.Contains("AllowDangerous is not set", StringComparison.Ordinal));
        }

        /// <summary>
        /// Resource changes produce create update and delete operations.
        /// </summary>
        [Fact]
        public void ResourceChangesProduceCreateUpdateAndDeleteOperations()
        {
            var currentResources = new DesiredResources
            {
                Interfaces =
                [
                    PlannerTestData.Interface("lan", "lan0", mtu: 1400),
                    PlannerTestData.Interface("old", "old0")
                ],
                Tunnels =
                [
                    PlannerTestData.WireGuardTunnel("wg-old", "wgold", mtu: 1400),
                    PlannerTestData.WireGuardTunnel("wg-gone", "wggone")
                ],
                Secrets =
                [
                    PlannerTestData.Secret("alpha", "v1"),
                    PlannerTestData.Secret("obsolete", "old")
                ]
            };

            var desiredResources = new DesiredResources
            {
                Interfaces =
                [
                    PlannerTestData.Interface("lan", "lan0", mtu: 1420),
                    PlannerTestData.Interface("new", "new0")
                ],
                Tunnels =
                [
                    PlannerTestData.WireGuardTunnel("wg-old", "wgold", mtu: 1420),
                    PlannerTestData.WireGuardTunnel("wg-new", "wgnew")
                ],
                Secrets =
                [
                    PlannerTestData.Secret("alpha", "v2"),
                    PlannerTestData.Secret("beta", "new")
                ]
            };

            var current = PlannerTestData.State(resources: currentResources, generation: 7);
            var manifest = PlannerTestData.Manifest(resources: desiredResources);

            var result = DesiredStatePlanner.Plan(current, manifest);

            Assert.True(result.Changed);
            Assert.False(result.BirdConfChanged);
            Assert.False(result.RequiresConfirmation);
            Assert.Equal(7L, result.BaseGeneration);

            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.InterfaceUpdate && operation.Target == "lan");
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.InterfaceCreate && operation.Target == "new");
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.InterfaceDelete && operation.Target == "old" && operation.Destructive);
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.TunnelUpdate && operation.Target == "wg-old");
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.TunnelCreate && operation.Target == "wg-new");
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.TunnelDelete && operation.Target == "wg-gone" && operation.Destructive);
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.SecretUpdate && operation.Target == "alpha");
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.SecretAdd && operation.Target == "beta");
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.SecretDelete && operation.Target == "obsolete" && operation.Destructive);
        }

        /// <summary>
        /// Physical interface mtu change requires confirmation.
        /// </summary>
        [Fact]
        public void PhysicalInterfaceMtuChangeRequiresConfirmation()
        {
            var currentResources = new DesiredResources
            {
                Interfaces =
                [
                    PlannerTestData.Interface(
                        "uplink",
                        "eth0",
                        InterfaceKind.Physical,
                        mtu: 1500,
                        addresses: [PlannerTestData.Address("10.0.0.1/24")])
                ]
            };

            var desiredResources = new DesiredResources
            {
                Interfaces =
                [
                    PlannerTestData.Interface(
                        "uplink",
                        "eth0",
                        InterfaceKind.Physical,
                        mtu: 9000,
                        addresses: [PlannerTestData.Address("10.0.0.1/24")])
                ]
            };

            var result = DesiredStatePlanner.Plan(
                PlannerTestData.State(resources: currentResources),
                PlannerTestData.Manifest(resources: desiredResources));

            Assert.True(result.Changed);
            Assert.True(result.RequiresConfirmation);
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.InterfaceUpdate && operation.Target == "uplink");
            Assert.Contains(
                result.Warnings,
                static warning => warning.Contains("Physical interface 'eth0'", StringComparison.Ordinal));
        }

        /// <summary>
        /// Physical interface down is destructive and requires confirmation.
        /// </summary>
        [Fact]
        public void PhysicalInterfaceDownIsDestructiveAndRequiresConfirmation()
        {
            var currentResources = new DesiredResources
            {
                Interfaces =
                [
                    PlannerTestData.Interface(
                        "uplink",
                        "eth0",
                        InterfaceKind.Physical,
                        addresses: [PlannerTestData.Address("10.0.0.1/24")])
                ]
            };

            var desiredResources = new DesiredResources
            {
                Interfaces =
                [
                    PlannerTestData.Interface(
                        "uplink",
                        "eth0",
                        InterfaceKind.Physical,
                        DesiredPresence.Down,
                        addresses: [PlannerTestData.Address("10.0.0.1/24")])
                ]
            };

            var result = DesiredStatePlanner.Plan(
                PlannerTestData.State(resources: currentResources),
                PlannerTestData.Manifest(resources: desiredResources));

            Assert.True(result.RequiresConfirmation);
            var operation = Assert.Single(result.Operations);
            Assert.Equal(PlanOperationKind.InterfaceUpdate, operation.Kind);
            Assert.True(operation.Destructive);
            Assert.Contains(result.Warnings, static warning => warning.Contains("Destructive operation:", StringComparison.Ordinal));
        }

        /// <summary>
        /// Physical interface deletion requires confirmation.
        /// </summary>
        [Fact]
        public void PhysicalInterfaceDeletionRequiresConfirmation()
        {
            var currentResources = new DesiredResources
            {
                Interfaces =
                [
                    PlannerTestData.Interface("uplink", "eth0", InterfaceKind.Physical),
                    PlannerTestData.Interface("lan", "lan0")
                ]
            };

            var desiredResources = new DesiredResources
            {
                Interfaces = [PlannerTestData.Interface("lan", "lan0")]
            };

            var result = DesiredStatePlanner.Plan(
                PlannerTestData.State(resources: currentResources),
                PlannerTestData.Manifest(resources: desiredResources));

            Assert.True(result.Changed);
            Assert.True(result.RequiresConfirmation);
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.InterfaceDelete && operation.Target == "uplink" && operation.Destructive);
            Assert.Contains(
                result.Warnings,
                static warning => warning.Contains("would be deleted", StringComparison.Ordinal));
        }

        /// <summary>
        /// Physical interface creation requires confirmation.
        /// </summary>
        [Fact]
        public void PhysicalInterfaceCreationRequiresConfirmation()
        {
            var desiredResources = new DesiredResources
            {
                Interfaces = [PlannerTestData.Interface("uplink", "eth0", InterfaceKind.Physical)]
            };

            var result = DesiredStatePlanner.Plan(
                PlannerTestData.State(),
                PlannerTestData.Manifest(resources: desiredResources));

            Assert.True(result.RequiresConfirmation);
            Assert.Contains(result.Operations, static operation => operation.Kind == PlanOperationKind.InterfaceCreate);
        }

        /// <summary>
        /// Tunnel only change does not regenerate bird configuration.
        /// </summary>
        [Fact]
        public void TunnelOnlyChangeDoesNotRegenerateBirdConfiguration()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var blocks = new[] { PlannerTestData.Block("node.id", "router id 172.20.0.1;\n", blobs) };
            var hash = PlannerTestData.GenerateBirdConfHash(blocks, blobs: blobs);
            var current = PlannerTestData.State(blocks, generatedBirdConfHash: hash);

            var desiredResources = new DesiredResources
            {
                Tunnels = [PlannerTestData.WireGuardTunnel("wg0", "wg0", addresses: ["10.10.0.1/24"])]
            };
            var manifest = PlannerTestData.Manifest(blocks, resources: desiredResources, blobs: blobs);

            var result = DesiredStatePlanner.Plan(current, manifest);

            Assert.True(result.Changed);
            Assert.False(result.BirdConfChanged);
            Assert.Equal(hash, result.GeneratedBirdConfHash);
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.TunnelCreate && operation.Target == "wg0");
            Assert.DoesNotContain(result.Operations, static operation => operation.Kind == PlanOperationKind.BirdConfUpdate);
            Assert.DoesNotContain(result.Operations, static operation => operation.Kind == PlanOperationKind.BirdReload);
        }

        /// <summary>
        /// Missing blob warns regenerates config and estimates upload size.
        /// </summary>
        [Fact]
        public void MissingBlobWarnsRegeneratesConfigAndEstimatesUploadSize()
        {
            var content = "router id 172.20.0.1;\n";
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var block = PlannerTestData.Block("node.id", content, blobs);
            var emptyBlobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var manifest = PlannerTestData.Manifest([block], blobs: emptyBlobs);

            var result = DesiredStatePlanner.Plan(null, manifest);

            Assert.True(result.Changed);
            Assert.True(result.BirdConfChanged);
            Assert.Equal(string.Empty, result.GeneratedBirdConfHash);
            Assert.Equal(Encoding.UTF8.GetByteCount(content), result.EstimatedBytes);
            Assert.Contains(
                result.Warnings,
                static warning => warning.StartsWith("Missing blob", StringComparison.Ordinal));
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.BlockAdd && operation.Target == "node.id");
        }

        /// <summary>
        /// Blob resolver supplies content for generation.
        /// </summary>
        [Fact]
        public void BlobResolverSuppliesContentForGeneration()
        {
            var content = "router id 172.20.0.1;\n";
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var block = PlannerTestData.Block("node.id", content, blobs);
            var contentBytes = Encoding.UTF8.GetBytes(content);
            var manifest = PlannerTestData.Manifest(
                [block],
                blobs: new Dictionary<string, byte[]>(StringComparer.Ordinal));

            var result = DesiredStatePlanner.Plan(
                null,
                manifest,
                sha256 => string.Equals(sha256, block.Sha256, StringComparison.Ordinal) ? contentBytes : null);

            Assert.Equal(0L, result.EstimatedBytes);
            Assert.DoesNotContain(result.Warnings, static warning => warning.StartsWith("Missing blob", StringComparison.Ordinal));
            Assert.Equal(
                PlannerTestData.GenerateBirdConfHash([block], blobs: blobs),
                result.GeneratedBirdConfHash);
            Assert.True(result.BirdConfChanged);
        }

        /// <summary>
        /// Invalid block replacement is reported as warning.
        /// </summary>
        [Fact]
        public void InvalidBlockReplacementIsReportedAsWarning()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var block = PlannerTestData.Block(
                "node.replaces",
                "filter dn42_import { accept; }\n",
                blobs,
                replacesGlobalBlockId: "global.missing");
            var manifest = PlannerTestData.Manifest([block], blobs: blobs);

            var result = DesiredStatePlanner.Plan(null, manifest);

            Assert.True(result.Changed);
            Assert.True(result.BirdConfChanged);
            Assert.Equal(string.Empty, result.GeneratedBirdConfHash);
            Assert.Contains(
                result.Warnings,
                static warning => warning.StartsWith("Bird configuration is invalid:", StringComparison.Ordinal));
            Assert.Contains(result.Operations, static operation => operation.Kind == PlanOperationKind.BlockAdd);
        }

        /// <summary>
        /// Disabled global block change is reported and excluded from generated config.
        /// </summary>
        [Fact]
        public void DisabledGlobalBlockChangeIsReportedAndExcludedFromGeneratedConfig()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var globalBlock = PlannerTestData.Block(
                "global.defines",
                "define DN42_ASN = 4242420000;\n",
                blobs,
                BirdBlockScope.Global,
                order: 10);
            var nodeBlock = PlannerTestData.Block("node.id", "router id 172.20.0.1;\n", blobs, order: 20);
            BirdBlockDescriptor[] blocks = [globalBlock, nodeBlock];

            var current = PlannerTestData.State(
                blocks,
                generatedBirdConfHash: PlannerTestData.GenerateBirdConfHash(blocks, blobs: blobs));
            var manifest = PlannerTestData.Manifest(
                blocks,
                blobs: blobs,
                disabledGlobalBlockIds: ["global.defines"]);

            var context = new PlannerContext
            {
                Current = current,
                Manifest = manifest,
                CurrentDisabledGlobalBlockIds = []
            };

            var result = DesiredStatePlanner.Plan(context);

            Assert.True(result.BirdConfChanged);
            Assert.Equal(1, result.BlocksChanged);
            Assert.Contains(
                result.Warnings,
                static warning => warning.Contains("Disabled global Bird block set changed", StringComparison.Ordinal));
            Assert.Equal(
                PlannerTestData.GenerateBirdConfHash(blocks, blobs: blobs, disabledGlobalBlockIds: ["global.defines"]),
                result.GeneratedBirdConfHash);
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.BirdConfUpdate && operation.Target == "bird.conf");
        }

        /// <summary>
        /// Secret value mismatch and undeclared secrets are reported.
        /// </summary>
        [Fact]
        public void SecretValueMismatchAndUndeclaredSecretsAreReported()
        {
            var desiredResources = new DesiredResources
            {
                Secrets = [PlannerTestData.Secret("alpha", "v1")]
            };
            var secretValues = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["alpha"] = "wrong",
                ["ghost"] = "value"
            };

            var manifest = PlannerTestData.Manifest(resources: desiredResources, secretValues: secretValues);
            var result = DesiredStatePlanner.Plan(null, manifest);

            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.SecretAdd && operation.Target == "alpha");
            Assert.Contains(
                result.Warnings,
                static warning => warning.Contains("does not match the declared SHA-256", StringComparison.Ordinal));
            Assert.Contains(
                result.Warnings,
                static warning => warning.Contains("undeclared secret 'ghost'", StringComparison.Ordinal));
        }

        /// <summary>
        /// Asset changes produce add update and delete operations.
        /// </summary>
        [Fact]
        public void AssetChangesProduceAddUpdateAndDeleteOperations()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var block = PlannerTestData.Block("node.id", "router id 172.20.0.1;\n", blobs);
            var currentAsset = PlannerTestData.Asset("asset1", "assets/one.conf", "one\n", blobs);
            var removedAsset = PlannerTestData.Asset("asset2", "assets/two.conf", "two\n", blobs);
            var current = PlannerTestData.State(
                [block],
                [currentAsset, removedAsset],
                generatedBirdConfHash: PlannerTestData.GenerateBirdConfHash(
                    [block],
                    [currentAsset, removedAsset],
                    blobs));

            var updatedAsset = PlannerTestData.Asset("asset1", "assets/one.conf", "one-updated\n", blobs);
            var addedAsset = PlannerTestData.Asset("asset3", "assets/three.conf", "three\n", blobs);
            var manifest = PlannerTestData.Manifest([block], [updatedAsset, addedAsset], blobs: blobs);

            var result = DesiredStatePlanner.Plan(current, manifest);

            Assert.True(result.Changed);
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.AssetUpdate && operation.Target == "asset1");
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.AssetAdd && operation.Target == "asset3");
            Assert.Contains(
                result.Operations,
                static operation => operation.Kind == PlanOperationKind.AssetDelete && operation.Target == "asset2" && operation.Destructive);
            Assert.DoesNotContain(result.Operations, static operation => operation.Kind == PlanOperationKind.BlockUpdate);
        }

        /// <summary>
        /// Tunnel update to down is destructive.
        /// </summary>
        [Fact]
        public void TunnelUpdateToDownIsDestructive()
        {
            var currentResources = new DesiredResources
            {
                Tunnels = [PlannerTestData.WireGuardTunnel("wg0", "wg0")]
            };
            var desiredResources = new DesiredResources
            {
                Tunnels = [PlannerTestData.WireGuardTunnel("wg0", "wg0", DesiredPresence.Down)]
            };

            var result = DesiredStatePlanner.Plan(
                PlannerTestData.State(resources: currentResources),
                PlannerTestData.Manifest(resources: desiredResources));

            var operation = Assert.Single(result.Operations);
            Assert.Equal(PlanOperationKind.TunnelUpdate, operation.Kind);
            Assert.True(operation.Destructive);
            Assert.Contains(result.Warnings, static warning => warning.Contains("Destructive operation:", StringComparison.Ordinal));
        }

        /// <summary>
        /// Address and peer ordering does not produce changes.
        /// </summary>
        [Fact]
        public void AddressAndPeerOrderingDoesNotProduceChanges()
        {
            var settings = new WireGuardSettings
            {
                ListenPort = 51820,
                Peers =
                [
                    new WireGuardPeer
                    {
                        PublicKey = "peer-a",
                        AllowedIps = ["10.0.0.0/24", "fd00::/64"]
                    },
                    new WireGuardPeer
                    {
                        PublicKey = "peer-b",
                        AllowedIps = ["10.1.0.0/24"]
                    }
                ]
            };

            var currentResources = new DesiredResources
            {
                Interfaces =
                [
                    PlannerTestData.Interface(
                        "lan",
                        "lan0",
                        addresses:
                        [
                            PlannerTestData.Address("10.0.0.1/24", label: "primary"),
                            PlannerTestData.Address("fd00::1/64")
                        ])
                ],
                Tunnels =
                [
                    PlannerTestData.WireGuardTunnel("wg0", "wg0", addresses: ["10.10.0.1/24", "fd00:10::1/64"], settings: settings)
                ]
            };

            var reorderedSettings = new WireGuardSettings
            {
                ListenPort = 51820,
                Peers =
                [
                    new WireGuardPeer
                    {
                        PublicKey = "peer-b",
                        AllowedIps = ["10.1.0.0/24"]
                    },
                    new WireGuardPeer
                    {
                        PublicKey = "peer-a",
                        AllowedIps = ["fd00::/64", "10.0.0.0/24"]
                    }
                ]
            };

            var desiredResources = new DesiredResources
            {
                Interfaces =
                [
                    PlannerTestData.Interface(
                        "lan",
                        "lan0",
                        addresses:
                        [
                            PlannerTestData.Address("fd00::1/64"),
                            PlannerTestData.Address("10.0.0.1/24", label: "primary")
                        ])
                ],
                Tunnels =
                [
                    PlannerTestData.WireGuardTunnel("wg0", "wg0", addresses: ["fd00:10::1/64", "10.10.0.1/24"], settings: reorderedSettings)
                ]
            };

            var result = DesiredStatePlanner.Plan(
                PlannerTestData.State(resources: currentResources),
                PlannerTestData.Manifest(resources: desiredResources));

            Assert.False(result.Changed);
            Assert.Empty(result.Operations);
        }
    }
}
