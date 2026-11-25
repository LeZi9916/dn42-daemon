using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.State;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Contains unit tests for state store.
    /// </summary>
    public sealed class StateStoreTests
    {
        /// <summary>
        /// Blobs are content addressed and readable.
        /// </summary>
        [Fact]
        public void BlobsAreContentAddressedAndReadable()
        {
            var root = CreateTempDirectory();
            try
            {
                var store = new StateStore(root);
                var content = System.Text.Encoding.UTF8.GetBytes("define A = 1;");
                var hash = store.PutBlob(content);

                Assert.True(store.HasBlob(hash));
                Assert.True(store.TryGetBlob(hash, out var loaded));
                Assert.Equal(content, loaded);
                Assert.False(store.TryGetBlob(new string('0', 64), out _));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        /// <summary>
        /// State and generations round trip.
        /// </summary>
        [Fact]
        public void StateAndGenerationsRoundTrip()
        {
            var root = CreateTempDirectory();
            try
            {
                var store = new StateStore(root);
                var state = new StateSnapshot
                {
                    NodeName = "cn1",
                    CurrentGeneration = 1,
                    CurrentGenerationId = "abc",
                    GeneratedBirdConfHash = new string('a', 64)
                };
                store.SaveState(state);
                var loaded = store.LoadState();
                Assert.NotNull(loaded);
                Assert.Equal("cn1", loaded.NodeName);

                var record = new GenerationRecord
                {
                    Generation = 1,
                    GenerationId = "abc",
                    CreatedAt = DateTimeOffset.UtcNow,
                    Actor = "test",
                    BirdConfHash = new string('a', 64)
                };
                var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
                {
                    ["bird.conf"] = System.Text.Encoding.UTF8.GetBytes("# test\n"),
                    ["blocks/global/global.a.conf"] = System.Text.Encoding.UTF8.GetBytes("define A = 1;\n")
                };
                store.SaveGeneration(record, files);

                var generation = store.LoadGeneration(1);
                Assert.NotNull(generation);
                Assert.Equal("abc", generation.GenerationId);
                var loadedFiles = store.LoadGenerationFiles(1);
                Assert.Equal(files.Count, loadedFiles.Count);
                Assert.Equal(files["bird.conf"], loadedFiles["bird.conf"]);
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
