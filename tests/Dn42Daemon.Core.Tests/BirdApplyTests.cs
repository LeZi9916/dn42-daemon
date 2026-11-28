using Dn42Daemon.Contracts.Hashing;
using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Process;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for bird apply.
/// </summary>
public sealed class BirdApplyTests
{
    /// <summary>Indicates whether generated Unix file modes can be verified.</summary>
    public static bool IsLinux => OperatingSystem.IsLinux();

    /// <summary>Restricts an installed generation without touching unrelated files.</summary>
    [Fact(SkipUnless = nameof(IsLinux), Skip = "Linux file permissions are required.")]
    public async Task ExistingGeneratedFilesCanBeRestrictedWithoutRewriting()
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var root = CreateTempDirectory();
        try
        {
            var generated = CreateGeneratedConfig();
            await BirdConfigApplier.ApplyAsync(root, generated, TestContext.Current.CancellationToken);
            var managed = Path.Combine(root, "bird.conf");
            var unrelated = Path.Combine(root, "unmanaged.txt");
            await File.WriteAllTextAsync(unrelated, "local", TestContext.Current.CancellationToken);
            const UnixFileMode PublicRead = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
            File.SetUnixFileMode(managed, PublicRead);
            File.SetUnixFileMode(unrelated, PublicRead);

            BirdConfigApplier.RestrictInstalledTree(root, "bird.conf", configReadGroup: null);

            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(managed));
            Assert.Equal(PublicRead, File.GetUnixFileMode(unrelated));
            Assert.Equal(generated.Files["bird.conf"], File.ReadAllBytes(managed));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// Applier writes generated files and preserves scripts.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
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

    /// <summary>
    /// Applier deletes stale managed files.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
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

    /// <summary>
    /// Validator reports process failure.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ValidatorReportsProcessFailure()
    {
        var runner = new BirdTestProcessRunner(new ProcessResult { ExitCode = 1, StandardError = "syntax error" });
        var validator = new BirdConfigValidator(runner, "/usr/sbin/bird", TimeSpan.FromSeconds(1), null, useSystemd: true);

        var result = await validator.ValidateAsync(
            CreateGeneratedConfig(),
            "/etc/bird",
            TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(1, result.ExitCode);
        Assert.Contains("-p", runner.LastArguments);
        Assert.Contains(runner.LastArguments, static argument =>
            argument.StartsWith("--property=RootDirectory=", StringComparison.Ordinal));
        Assert.Contains("--property=ProtectSystem=strict", runner.LastArguments);
        Assert.Contains("--property=DynamicUser=yes", runner.LastArguments);
        Assert.Contains("--property=PrivateNetwork=yes", runner.LastArguments);
    }

    /// <summary>
    /// Reloader throws on failure.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ReloaderThrowsOnFailure()
    {
        var runner = new BirdTestProcessRunner(new ProcessResult { ExitCode = 1, StandardError = "failed" });
        var reloader = new BirdReloader(runner, "/usr/sbin/birdc", TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<BirdConfigurationException>(() => reloader.ReloadAsync(TestContext.Current.CancellationToken));
        Assert.Equal(["configure"], runner.LastArguments);
    }

    /// <summary>Verifies the configured control socket is used for BIRD reloads.</summary>
    /// <returns>A task that completes once the command arguments have been verified.</returns>
    [Fact]
    public async Task ReloaderUsesConfiguredSocket()
    {
        var runner = new BirdTestProcessRunner(new ProcessResult());
        var reloader = new BirdReloader(runner, "/usr/sbin/birdc", TimeSpan.FromSeconds(1), "/run/bird-custom.ctl");

        await reloader.ReloadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(["-s", "/run/bird-custom.ctl", "configure"], runner.LastArguments);
    }

    /// <summary>
    /// Creates generated config.
    /// </summary>
    /// <param name="birdRoot">The bird root.</param>
    /// <returns>The computed result.</returns>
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
            birdRoot,
            "bird.conf",
            blocks,
            [],
            [],
            new Dictionary<string, byte[]> { [hash] = content });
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

    /// <summary>
    /// Provides the bird test process runner implementation used by tests.
    /// </summary>
    private sealed class BirdTestProcessRunner : IProcessRunner
    {
        /// <summary>
        /// Stores the _result value used by tests.
        /// </summary>
        private readonly ProcessResult _result;

        /// <summary>
        /// Initializes a new instance of the BirdTestProcessRunner class.
        /// </summary>
        /// <param name="result">The result.</param>
        public BirdTestProcessRunner(ProcessResult result)
        {
            _result = result;
        }

        /// <summary>
        /// Gets or sets the last arguments.
        /// </summary>
        public IReadOnlyList<string> LastArguments { get; private set; } = [];

        /// <summary>
        /// Performs run async.
        /// </summary>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The arguments.</param>
        /// <param name="timeout">The timeout.</param>
        /// <param name="workingDirectory">The working directory.</param>
        /// <param name="cancellationToken">The token to monitor for cancellation requests.</param>
        /// <returns>A task that represents the asynchronous operation.</returns>
        public Task<ProcessResult> RunAsync(
            string fileName,
            IReadOnlyList<string> arguments,
            TimeSpan timeout,
            string? workingDirectory,
            CancellationToken cancellationToken)
        {
            LastArguments = arguments;
            return Task.FromResult(fileName == "/usr/bin/ldd" ? new ProcessResult { ExitCode = 0 } : _result);
        }
    }
}
