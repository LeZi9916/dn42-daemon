using Dn42Daemon.Core.Project;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    public sealed class ProjectStoreTests
    {
        [Fact]
        public void ImportSaveAndReloadRoundTripsRefs()
        {
            var root = CreateTempDirectory();
            try
            {
                var imported = ProjectStore.Import(TestPaths.RefsRoot, root);
                Assert.Equal(12, imported.Project.Nodes.Count);

                var snapshot = ProjectStore.Load(root);
                Assert.Equal(12, snapshot.Project.Nodes.Count);
                Assert.Contains(snapshot.Assets, static asset => asset.Id == "legacy.suspended_routes_custom");
                Assert.Contains(snapshot.GlobalBlocks.Blocks, static block => block.Id == "global.conf.d.dn42net.conf");
                Assert.Contains(snapshot.NodeBlocks["cn1"].Blocks, static block => block.Id == "node.id");
                Assert.Equal(4, snapshot.NodeBlocks["cn1"].Blocks.Count(static block => block.Kind == Contracts.Models.BirdBlockKind.Protocol));

                var secondRoot = CreateTempDirectory();
                try
                {
                    ProjectStore.Save(secondRoot, snapshot);
                    var reloaded = ProjectStore.Load(secondRoot);
                    Assert.Equal(snapshot.GlobalBlocks.Blocks.Count, reloaded.GlobalBlocks.Blocks.Count);
                    Assert.Equal(
                        snapshot.NodeBlocks["cn1"].Blocks.Count,
                        reloaded.NodeBlocks["cn1"].Blocks.Count);
                    Assert.Equal(
                        snapshot.GlobalBlocks.Blocks.Single(static block => block.Id == "global.conf.d.dn42net.conf").Content,
                        reloaded.GlobalBlocks.Blocks.Single(static block => block.Id == "global.conf.d.dn42net.conf").Content);
                }
                finally
                {
                    Directory.Delete(secondRoot, recursive: true);
                }
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public void ImportCopiesLegacyScripts()
        {
            var root = CreateTempDirectory();
            try
            {
                ProjectStore.Import(TestPaths.RefsRoot, root);
                Assert.True(File.Exists(Path.Combine(root, "legacy", "cn1", "update_conf_core.sh")));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
