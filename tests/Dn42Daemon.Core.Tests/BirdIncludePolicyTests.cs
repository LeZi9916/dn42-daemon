using Dn42Daemon.Core.Bird;
using Dn42Daemon.Core.Process;
using System.Text;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>Tests BIRD node include capture, filesystem confinement and sandbox execution.</summary>
public sealed class BirdIncludePolicyTests
{
    /// <summary>Indicates whether the current operating system supports BIRD's Unix pathname syntax.</summary>
    public static bool UnixPlatform => OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    /// <summary>Indicates whether the operator configured a disposable Linux systemd sandbox smoke test.</summary>
    public static bool RunLinuxSandboxSmoke =>
        OperatingSystem.IsLinux() &&
        Environment.GetEnvironmentVariable("DN42_BIRD_SANDBOX_SMOKE") == "1";

    /// <summary>Gets whether to run the real Bubblewrap worker on this disposable Linux host.</summary>
    public static bool RunBubblewrapSmoke =>
        OperatingSystem.IsLinux() &&
        Environment.GetEnvironmentVariable("DN42_BIRD_BUBBLEWRAP_SMOKE") == "1";

    /// <summary>Registers files individually and replays their captured contents on historical apply.</summary>
    /// <returns>A task that completes once the regression assertions have run.</returns>
    [Fact(Skip = "BIRD include paths require Unix.", SkipUnless = nameof(UnixPlatform))]
    public async Task CapturesNestedFilesAndReplaysOnlyRecordedBytes()
    {
        using var workspace = new Workspace();
        var outer = Path.Combine(workspace.Root, "outer.conf");
        var inner = Path.Combine(workspace.Root, "inner.conf");
        await File.WriteAllTextAsync(outer, "include \"inner.conf\";\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(inner, "define CAPTURED_VALUE = 7;\n", TestContext.Current.CancellationToken);
        var source = Configuration("include \"" + outer + "\";\n");

        Assert.Throws<BirdConfigurationException>(() => BirdIncludePolicy.Prepare(source, workspace.BirdRoot, [outer]));
        var first = BirdIncludePolicy.Prepare(source, workspace.BirdRoot, [outer, inner]);
        var snapshots = first.Files.Where(static pair =>
            pair.Key.StartsWith(BirdIncludePolicy.SnapshotPrefix, StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, snapshots.Length);
        Assert.Contains(snapshots, static pair => Encoding.UTF8.GetString(pair.Value) == "define CAPTURED_VALUE = 7;\n");
        Assert.DoesNotContain(outer, first.BirdConf, StringComparison.Ordinal);

        await File.WriteAllTextAsync(inner, "define CAPTURED_VALUE = 12;\n", TestContext.Current.CancellationToken);
        var updated = BirdIncludePolicy.Prepare(source, workspace.BirdRoot, [outer, inner]);
        Assert.NotEqual(first.BirdConfHash, updated.BirdConfHash);

        File.Delete(outer);
        File.Delete(inner);
        var replay = BirdIncludePolicy.Prepare(source, workspace.BirdRoot, [outer, inner], first.Files);
        Assert.Equal(first.BirdConfHash, replay.BirdConfHash);
        foreach (var (key, content) in first.Files)
        {
            Assert.Equal(content, replay.Files[key]);
        }
    }

    /// <summary>Rejects cross-tree glob patterns and preserves comments and quoted data.</summary>
    [Fact(Skip = "BIRD include paths require Unix.", SkipUnless = nameof(UnixPlatform))]
    public void ExactFileMatchingDoesNotInterpretComments()
    {
        using var workspace = new Workspace();
        var text = """
            # include "/outside/comment.conf";
            /*
            include "/outside/multiline.conf";
            */
            define TEXT = "include \"/outside/text.conf\";";
            """;
        var candidate = BirdIncludePolicy.Prepare(Configuration(text), workspace.BirdRoot, []);
        Assert.Equal(text, candidate.BirdConf);

        Assert.Throws<BirdConfigurationException>(() => BirdIncludePolicy.Prepare(
            Configuration("include \"/outside/*.conf\";\n"), workspace.BirdRoot, []));
    }

    /// <summary>Protects local registration paths from later cleanup of managed project assets.</summary>
    [Fact(Skip = "BIRD include paths require Unix.", SkipUnless = nameof(UnixPlatform))]
    public void RejectsRegistrationInsideTheManagedOutputTree()
    {
        using var workspace = new Workspace();
        var file = Path.Combine(workspace.BirdRoot, "assets", "local.conf");

        Assert.Throws<BirdConfigurationException>(() => BirdIncludePolicy.Prepare(
            Configuration("include \"" + file + "\";\n"), workspace.BirdRoot, [file]));
    }

    /// <summary>Rejects explicitly registered symbolic links without following them.</summary>
    [Fact(Skip = "Unix symlink support is required.", SkipUnless = nameof(UnixPlatform))]
    public void RejectsRegisteredFileSymlink()
    {
        using var workspace = new Workspace();
        var target = Path.Combine(workspace.Root, "source.conf");
        var link = Path.Combine(workspace.Root, "approved.conf");
        File.WriteAllText(target, "define ALLOWED = 1;\n");
        File.CreateSymbolicLink(link, target);

        Assert.Throws<BirdConfigurationException>(() => BirdIncludePolicy.Prepare(
            Configuration("include \"" + link + "\";\n"), workspace.BirdRoot, [link]));
    }

    /// <summary>Rejects symlinked managed directories before they can affect the live configuration.</summary>
    /// <returns>A task that completes once the regression assertions have run.</returns>
    [Fact(Skip = "Unix symlink support is required.", SkipUnless = nameof(UnixPlatform))]
    public async Task SymlinkedManagedDirectoryCannotBeWrittenOrPruned()
    {
        using var workspace = new Workspace();
        var target = Path.Combine(workspace.Root, "unmanaged");
        Directory.CreateDirectory(target);
        var sentinel = Path.Combine(target, "keep");
        File.WriteAllText(sentinel, "untouched");
        Directory.CreateDirectory(workspace.BirdRoot);
        Directory.CreateSymbolicLink(Path.Combine(workspace.BirdRoot, "assets"), target);

        await Assert.ThrowsAsync<BirdConfigurationException>(() => BirdConfigApplier.ApplyAsync(
            workspace.BirdRoot, Configuration("router id 192.0.2.1;\n"), TestContext.Current.CancellationToken));

        Assert.False(File.Exists(Path.Combine(workspace.BirdRoot, "bird.conf")));
        Assert.Equal("untouched", File.ReadAllText(sentinel));
    }

    /// <summary>Restores original bytes and removes the main file if it was absent before apply.</summary>
    /// <returns>A task that completes once the regression assertions have run.</returns>
    [Fact]
    public async Task CaptureAndRestoreRecoversPreexistingFiles()
    {
        using var workspace = new Workspace();
        var assets = Path.Combine(workspace.BirdRoot, "assets");
        Directory.CreateDirectory(assets);
        var oldAsset = Path.Combine(assets, "persist.conf");
        await File.WriteAllTextAsync(oldAsset, "old", TestContext.Current.CancellationToken);
        var original = BirdConfigApplier.Capture(workspace.BirdRoot, "bird.conf");
        var candidate = Configuration("router id 192.0.2.1;\n");
        candidate.Files["assets/new.conf"] = "new"u8.ToArray();
        await BirdConfigApplier.ApplyAsync(workspace.BirdRoot, candidate, TestContext.Current.CancellationToken);
        if (OperatingSystem.IsLinux())
        {
            var rootConfiguration = Path.Combine(workspace.BirdRoot, "bird.conf");
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(rootConfiguration));
        }

        await BirdConfigApplier.RestoreAsync(workspace.BirdRoot, "bird.conf", original, TestContext.Current.CancellationToken);
        Assert.False(File.Exists(Path.Combine(workspace.BirdRoot, "bird.conf")));
        Assert.False(File.Exists(Path.Combine(assets, "new.conf")));
        Assert.Equal("old", File.ReadAllText(oldAsset));
    }

    /// <summary>Verifies actual BIRD receives the snapshot and cannot read a benign unstaged host file.</summary>
    /// <returns>A task that completes once the real systemd smoke checks have run.</returns>
    [Fact(Skip = "Requires an isolated Linux systemd host, sudo/root and BIRD2.", SkipUnless = nameof(RunLinuxSandboxSmoke))]
    public async Task LinuxSystemdWorkerReadsOnlyStagedBirdInputs()
    {
        Assert.True(BirdConfigValidator.UsesSystemd);
        await AssertWorkerReadsOnlyStagedInputs();
    }

    /// <summary>Exercises the non-systemd worker with real BIRD and mount/network namespaces.</summary>
    /// <returns>A task that completes once the Bubblewrap smoke checks have run.</returns>
    [Fact(Skip = "Requires Linux without systemd, Bubblewrap, prlimit and BIRD2.", SkipUnless = nameof(RunBubblewrapSmoke))]
    public async Task LinuxBubblewrapWorkerReadsOnlyStagedBirdInputs()
    {
        Assert.False(BirdConfigValidator.UsesSystemd);
        await AssertWorkerReadsOnlyStagedInputs();
    }

    /// <summary>Checks that sandbox errors and timeouts fail validation and remove staged inputs.</summary>
    /// <param name="timedOut">Whether the fake worker reports a timeout instead of an error.</param>
    /// <returns>A task that completes once the assertions have run.</returns>
    [Theory(Skip = "Uses Unix executable paths.", SkipUnless = nameof(UnixPlatform))]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BubblewrapWorkerFailureDoesNotFallBack(bool timedOut)
    {
        using var workspace = new Workspace();
        var timeout = TimeSpan.FromSeconds(3);
        var runner = new BubblewrapRunner(timedOut, workspace.BirdRoot, timeout);
        var validator = new BirdConfigValidator(runner, "/usr/sbin/bird", timeout, workspace.Root, useSystemd: false);
        var validated = await validator.ValidateAsync(
            Configuration("router id 192.0.2.1;"), workspace.BirdRoot, TestContext.Current.CancellationToken);

        Assert.Equal(2, runner.Calls);
        Assert.False(validated.Success);
        Assert.Equal(timedOut, validated.TimedOut);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(workspace.Root, "bird-validation")));
    }

    /// <summary>Checks that real BIRD reads captured includes and cannot read an unstaged host file.</summary>
    /// <returns>A task that completes once the assertions have run.</returns>
    private static async Task AssertWorkerReadsOnlyStagedInputs()
    {
        using var workspace = new Workspace("/run");
        var registered = Path.Combine(workspace.Root, "registered.conf");
        var outside = Path.Combine(workspace.Root, "outside.conf");
        await File.WriteAllTextAsync(registered, "define VALIDATED = 7;\n", TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(outside, "define UNSTAGED = 8;\n", TestContext.Current.CancellationToken);
        var input = Configuration("router id 192.0.2.1;\nprotocol device {}\ninclude \"" + registered + "\";\ndefine REQUIRED_VALUE = VALIDATED;\n");
        var candidate = BirdIncludePolicy.Prepare(input, workspace.BirdRoot, [registered]);

        await File.WriteAllTextAsync(registered, "not valid Bird configuration\n", TestContext.Current.CancellationToken);
        var validator = new BirdConfigValidator(new ProcessRunner(), "/usr/sbin/bird", TimeSpan.FromSeconds(15), workspace.Root);
        var accepted = await validator.ValidateAsync(candidate, workspace.BirdRoot, TestContext.Current.CancellationToken);
        Assert.True(accepted.Success, accepted.StandardError);

        // Exercise defense in depth with a benign file omitted from the sandbox's bind mounts.
        var unstaged = Configuration("router id 192.0.2.1;\nprotocol device {}\ninclude \"" + outside + "\";\ndefine REQUIRED_VALUE = UNSTAGED;\n");
        var rejected = await validator.ValidateAsync(unstaged, workspace.BirdRoot, TestContext.Current.CancellationToken);
        Assert.False(rejected.Success);
        Assert.Contains("Unable to open included file", rejected.StandardError, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Checks the mount and process isolation arguments without starting external programs.</summary>
    /// <param name="timedOut">Whether the fake worker reports a timeout.</param>
    /// <param name="birdRoot">The virtual BIRD configuration directory.</param>
    /// <param name="workerTimeout">The configured deadline for Bubblewrap.</param>
    private sealed class BubblewrapRunner(bool timedOut, string birdRoot, TimeSpan workerTimeout) : IProcessRunner
    {
        /// <summary>Gets the number of external commands requested.</summary>
        internal int Calls { get; private set; }

        /// <inheritdoc/>
        public Task<ProcessResult> RunAsync(
            string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, string? workingDirectory,
            CancellationToken cancellationToken)
        {
            Calls++;
            if (Calls == 1)
            {
                Assert.Equal("/usr/bin/ldd", fileName);
                Assert.Equal(["--", "/usr/sbin/bird"], arguments);
                return Task.FromResult(new ProcessResult
                {
                    StandardError = "/lib/ld-musl-aarch64.so.1 (0x400000)\n",
                    StandardOutput = "libz.so.1 => /lib/libz.so.1 (0x410000)\n"
                });
            }

            Assert.Equal("/usr/bin/prlimit", fileName);
            Assert.Equal(workerTimeout, timeout);
            Assert.Contains("/usr/bin/bwrap", arguments);
            Assert.Contains("--unshare-all", arguments);
            Assert.Contains("--disable-userns", arguments);
            Assert.Contains("--clearenv", arguments);
            Assert.Contains("--die-with-parent", arguments);
            Assert.DoesNotContain("--bind", arguments);
            var mounts = arguments.Select((argument, index) => (argument, index))
                .Where(static entry => entry.argument == "--ro-bind")
                .Select(entry => (Source: arguments[entry.index + 1], Destination: arguments[entry.index + 2]))
                .ToArray();
            Assert.Equal([birdRoot, "/usr/sbin/bird", "/lib/libz.so.1", "/lib/ld-musl-aarch64.so.1"],
                mounts.Select(static mount => mount.Destination));
            Assert.Equal("router id 192.0.2.1;", File.ReadAllText(Path.Combine(mounts[0].Source, "bird.conf")));
            Assert.Equal(["--", "/usr/sbin/bird", "-p", "-c", Path.Combine(birdRoot, "bird.conf")],
                arguments.TakeLast(5));
            return Task.FromResult(new ProcessResult { ExitCode = 1, TimedOut = timedOut });
        }
    }

    /// <summary>Builds a one-file candidate for the tests.</summary>
    /// <param name="text">Main BIRD configuration contents.</param>
    /// <returns>A generated configuration with its main file.</returns>
    private static BirdGeneratedConfig Configuration(string text)
    {
        return new BirdGeneratedConfig
        {
            BirdConf = text,
            Files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["bird.conf"] = Encoding.UTF8.GetBytes(text)
            }
        };
    }

    /// <summary>Owns the private, disposable test directory and corresponding virtual BIRD root.</summary>
    private sealed class Workspace : IDisposable
    {
        /// <summary>Creates the test directory under the given protected parent, or the system temporary directory.</summary>
        /// <param name="parent">Optional parent of the isolated fixture.</param>
        internal Workspace(string? parent = null)
        {
            Root = Path.Combine(parent ?? Path.GetTempPath(), "dn42-bird-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            BirdRoot = Path.Combine(Root, "bird");
        }

        /// <summary>Gets the root of the test fixture.</summary>
        internal string Root { get; }

        /// <summary>Gets the managed BIRD root within the fixture.</summary>
        internal string BirdRoot { get; }

        /// <inheritdoc/>
        public void Dispose()
        {
            Directory.Delete(Root, recursive: true);
        }
    }
}
