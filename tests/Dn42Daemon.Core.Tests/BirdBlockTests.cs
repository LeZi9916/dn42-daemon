using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Contains unit tests for bird block.
    /// </summary>
    public sealed class BirdBlockTests
    {
        /// <summary>
        /// Merge orders global and node blocks with replacement.
        /// </summary>
        [Fact]
        public void MergeOrdersGlobalAndNodeBlocksWithReplacement()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var blocks = new List<BirdBlockDescriptor>
            {
                Descriptor("global.a", BirdBlockScope.Global, 20, "define A = 1;\n", blobs),
                Descriptor("global.b", BirdBlockScope.Global, 30, "define B = 2;\n", blobs),
                Descriptor("node.id", BirdBlockScope.Node, 10, "define OWNIP = 1.1.1.1;\n", blobs),
                Descriptor("node.replace.b", BirdBlockScope.Node, 30, "define B = 3;\n", blobs, "global.b")
            };

            var generated = BirdConfigGenerator.Generate(
                "cn1",
                "/etc/bird",
                "bird.conf",
                blocks,
                [],
                [],
                blobs);

            var idIndex = generated.BirdConf.IndexOf("node.id.conf", StringComparison.Ordinal);
            var aIndex = generated.BirdConf.IndexOf("global.a.conf", StringComparison.Ordinal);
            var replacementIndex = generated.BirdConf.IndexOf("node.replace.b.conf", StringComparison.Ordinal);
            var bIndex = generated.BirdConf.IndexOf("global.b.conf", StringComparison.Ordinal);

            Assert.True(idIndex >= 0);
            Assert.True(aIndex > idIndex);
            Assert.True(replacementIndex > aIndex);
            Assert.Equal(-1, bIndex);
        }

        /// <summary>
        /// Disabled global block is omitted.
        /// </summary>
        [Fact]
        public void DisabledGlobalBlockIsOmitted()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var blocks = new List<BirdBlockDescriptor>
            {
                Descriptor("global.a", BirdBlockScope.Global, 10, "define A = 1;\n", blobs),
                Descriptor("global.b", BirdBlockScope.Global, 20, "define B = 2;\n", blobs)
            };

            var generated = BirdConfigGenerator.Generate(
                "cn1",
                "/etc/bird",
                "bird.conf",
                blocks,
                ["global.b"],
                [],
                blobs);

            Assert.Contains("global.a.conf", generated.BirdConf, StringComparison.Ordinal);
            Assert.DoesNotContain("global.b.conf", generated.BirdConf, StringComparison.Ordinal);
        }

        /// <summary>
        /// Order only change keeps block files and changes bird conf hash.
        /// </summary>
        [Fact]
        public void OrderOnlyChangeKeepsBlockFilesAndChangesBirdConfHash()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var first = new List<BirdBlockDescriptor>
            {
                Descriptor("global.a", BirdBlockScope.Global, 10, "define A = 1;\n", blobs),
                Descriptor("global.b", BirdBlockScope.Global, 20, "define B = 2;\n", blobs)
            };
            var second = new List<BirdBlockDescriptor>
            {
                Descriptor("global.a", BirdBlockScope.Global, 20, "define A = 1;\n", blobs),
                Descriptor("global.b", BirdBlockScope.Global, 10, "define B = 2;\n", blobs)
            };

            var firstGenerated = BirdConfigGenerator.Generate("cn1", "/etc/bird", "bird.conf", first, [], [], blobs);
            var secondGenerated = BirdConfigGenerator.Generate("cn1", "/etc/bird", "bird.conf", second, [], [], blobs);

            Assert.Equal(firstGenerated.Files["blocks/global/global.a.conf"], secondGenerated.Files["blocks/global/global.a.conf"]);
            Assert.NotEqual(firstGenerated.BirdConfHash, secondGenerated.BirdConfHash);
        }

        /// <summary>
        /// Duplicate replacement is rejected.
        /// </summary>
        [Fact]
        public void DuplicateReplacementIsRejected()
        {
            var blobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            var blocks = new List<BirdBlockDescriptor>
            {
                Descriptor("global.a", BirdBlockScope.Global, 10, "define A = 1;\n", blobs),
                Descriptor("node.a1", BirdBlockScope.Node, 10, "define A = 2;\n", blobs, "global.a"),
                Descriptor("node.a2", BirdBlockScope.Node, 11, "define A = 3;\n", blobs, "global.a")
            };

            Assert.Throws<BirdConfigurationException>(() => BirdConfigGenerator.Generate(
                "cn1",
                "/etc/bird",
                "bird.conf",
                blocks,
                [],
                [],
                blobs));
        }

        /// <summary>
        /// Missing blob is rejected.
        /// </summary>
        [Fact]
        public void MissingBlobIsRejected()
        {
            var blocks = new List<BirdBlockDescriptor>
            {
                new()
                {
                    Id = "global.a",
                    Scope = BirdBlockScope.Global,
                    Kind = BirdBlockKind.Defines,
                    Order = 10,
                    Sha256 = new string('a', 64),
                    Size = 10
                }
            };

            Assert.Throws<BirdConfigurationException>(() => BirdConfigGenerator.Generate(
                "cn1",
                "/etc/bird",
                "bird.conf",
                blocks,
                [],
                [],
                new Dictionary<string, byte[]>()));
        }

        /// <summary>
        /// Performs descriptor.
        /// </summary>
        /// <param name="id">The id.</param>
        /// <param name="scope">The scope.</param>
        /// <param name="order">The order.</param>
        /// <param name="content">The content.</param>
        /// <param name="blobs">The blobs.</param>
        /// <param name="replaces">The replaces.</param>
        /// <returns>The computed result.</returns>
        private static BirdBlockDescriptor Descriptor(
            string id,
            BirdBlockScope scope,
            int order,
            string content,
            Dictionary<string, byte[]> blobs,
            string? replaces = null)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(content);
            var hash = ContentHash.Sha256Hex(bytes);
            blobs[hash] = bytes;
            return new BirdBlockDescriptor
            {
                Id = id,
                Scope = scope,
                Kind = BirdBlockKind.Defines,
                Order = order,
                Enabled = true,
                ReplacesGlobalBlockId = replaces,
                Sha256 = hash,
                Size = bytes.LongLength
            };
        }
    }
}
