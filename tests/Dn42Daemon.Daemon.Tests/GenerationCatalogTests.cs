using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.State;
using Dn42Daemon.Daemon.Admin;
using Dn42Daemon.Daemon.Apply;
using Xunit;

namespace Dn42Daemon.Daemon.Tests
{
    /// <summary>
    /// Contains unit tests for generation catalog.
    /// </summary>
    public sealed class GenerationCatalogTests
    {
        /// <summary>
        /// Lists newest first and clamps the limit.
        /// </summary>
        [Fact]
        public void ListsNewestFirstAndClampsTheLimit()
        {
            var root = CreateTempDirectory();
            try
            {
                var store = new StateStore(root);
                for (var generation = 1; generation <= 3; generation++)
                {
                    store.SaveGeneration(
                        new GenerationRecord
                        {
                            Generation = generation,
                            GenerationId = "gen-" + generation,
                            CreatedAt = DateTimeOffset.UnixEpoch.AddMinutes(generation),
                            Actor = "admin",
                            BirdConfHash = new string('a', 64),
                            Blocks =
                            [
                                new BirdBlockDescriptor
                                {
                                    Id = "node.id",
                                    Scope = BirdBlockScope.Node,
                                    Kind = BirdBlockKind.Defines,
                                    Order = 10,
                                    Sha256 = new string('b', 64),
                                    Size = 1
                                }
                            ]
                        },
                        new Dictionary<string, byte[]>(StringComparer.Ordinal));
                }

                var all = GenerationCatalog.List(store, 0);
                Assert.Equal(3, all.Count);
                Assert.Equal(3, all[0].Generation);
                Assert.Equal(1, all[^1].Generation);
                Assert.Equal(1, all[0].BlockCount);

                var limited = GenerationCatalog.List(store, 2);
                Assert.Equal(2, limited.Count);
                Assert.Equal(3, limited[0].Generation);
                Assert.Equal(2, limited[1].Generation);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>
        /// Get returns record or throws generation not found.
        /// </summary>
        [Fact]
        public void GetReturnsRecordOrThrowsGenerationNotFound()
        {
            var root = CreateTempDirectory();
            try
            {
                var store = new StateStore(root);
                store.SaveGeneration(
                    new GenerationRecord
                    {
                        Generation = 4,
                        GenerationId = "gen-4",
                        CreatedAt = DateTimeOffset.UnixEpoch,
                        Actor = "admin",
                        BirdConfHash = new string('c', 64)
                    },
                    new Dictionary<string, byte[]>(StringComparer.Ordinal));

                var record = GenerationCatalog.Get(store, 4);
                Assert.Equal("gen-4", record.GenerationId);

                var exception = Assert.Throws<ApplyException>(() => GenerationCatalog.Get(store, 99));
                Assert.Equal("generation_not_found", exception.Code);
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>
        /// Creates temp directory.
        /// </summary>
        /// <returns>The resulting string.</returns>
        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
