using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Process;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    public sealed class BirdApplyTests
    {
        [Fact]
        public async Task ApplierWritesGeneratedFilesAndPreservesScripts()
        {
            var root = CreateTempDirectory();
            try
            {
                var scripts = Path.Combine(root, "scripts");
                Directory.CreateDirectory(scripts);
                await File.WriteAllTextAsync(
                    Path.Combine(scripts, "keep.sh"),
                    "#!/bin/sh\n",
                    TestContext.Current.CancellationToken);

                var generated = CreateGeneratedConfig();
                var result = await BirdConfigApplier.ApplyAsync(root, generated, TestContext.Current.CancellationToken);

                Assert.Contains("bird.conf", result.WrittenFiles);
                Assert.True(File.Exists(Path.Combine(root, "bird.conf")));
                Assert.True(File.Exists(Path.Combine(root, "blocks", "global", "global.a.conf")));
                Assert.True(File.Exists(Path.Combine(scripts, "keep.sh")));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task ApplierDeletesStaleManagedFiles()
        {
            var root = CreateTempDirectory();
            try
            {
                var staleDirectory = Path.Combine(root, "blocks", "global");
                Directory.CreateDirectory(staleDirectory);
                await File.WriteAllTextAsync(
                    Path.Combine(staleDirectory, "stale.conf"),
                    "define STALE = 1;\n",
                    TestContext.Current.CancellationToken);

                var result = await BirdConfigApplier.ApplyAsync(root, CreateGeneratedConfig(), TestContext.Current.CancellationToken);
                Assert.Contains("blocks/global/stale.conf", result.DeletedFiles);
                Assert.False(File.Exists(Path.Combine(staleDirectory, "stale.conf")));
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        }

        [Fact]
        public async Task ValidatorReportsProcessFailure()
        {
            var runner = new BirdTestProcessRunner(new ProcessResult { ExitCode = 1, StandardError = "syntax error" });
            var validator = new BirdConfigValidator(runner, "/usr/sbin/bird", TimeSpan.FromSeconds(1));

            var result = await validator.ValidateAsync(
                root => CreateGeneratedConfig(root),
                TestContext.Current.CancellationToken);

            Assert.False(result.Success);
            Assert.Equal(1, result.ExitCode);
            Assert.Contains("-p", string.Join(' ', runner.LastArguments));
        }

        [Fact]
        public async Task ReloaderThrowsOnFailure()
        {
            var runner = new BirdTestProcessRunner(new ProcessResult { ExitCode = 1, StandardError = "failed" });
            var reloader = new BirdReloader(runner, "/usr/sbin/birdc", TimeSpan.FromSeconds(1));

            await Assert.ThrowsAsync<BirdConfigurationException>(() => reloader.ReloadAsync(TestContext.Current.CancellationToken));
        }

        private static BirdGeneratedConfig CreateGeneratedConfig(string birdRoot = "/etc/bird")
        {
            var content = System.Text.Encoding.UTF8.GetBytes("define A = 1;\n");
            var hash = ContentHash.Sha256Hex(content);
            var blocks = new List<BirdBlockDescriptor>
            {
                new()
                {
                    Id = "global.a",
                    Scope = BirdBlockScope.Global,
                    Kind = BirdBlockKind.Defines,
                    Order = 10,
                    Sha256 = hash,
                    Size = content.LongLength
                }
            };

            return BirdConfigGenerator.Generate(
                "cn1",
                "/etc/bird",
                "bird.conf",
                blocks,
                [],
                [],
                new Dictionary<string, byte[]> { [hash] = content });
        }

        private static string CreateTempDirectory()
        {
            var path = Path.Combine(Path.GetTempPath(), "dn42-daemon-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return path;
        }

        private sealed class BirdTestProcessRunner : IProcessRunner
        {
            private readonly ProcessResult _result;

            public BirdTestProcessRunner(ProcessResult result)
            {
                _result = result;
            }

            public IReadOnlyList<string> LastArguments { get; private set; } = [];

            public Task<ProcessResult> RunAsync(
                string fileName,
                IReadOnlyList<string> arguments,
                TimeSpan timeout,
                string? workingDirectory,
                CancellationToken cancellationToken)
            {
                LastArguments = arguments;
                return Task.FromResult(_result);
            }
        }
    }
}
