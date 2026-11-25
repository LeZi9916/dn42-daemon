using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking.Persistence;
using System.ComponentModel;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Contains unit tests for ifupdown backend.
    /// </summary>
    public sealed class IfupdownBackendTests
    {
        /// <summary>
        /// Defines the DummyStanza value used by tests.
        /// </summary>
        private const string DummyStanza = """
            # Managed by dn42-daemon
            # Interface: dn42-dummy0 (Dummy)
            auto dn42-dummy0
            iface dn42-dummy0 inet manual
                pre-up ip link add name dn42-dummy0 type dummy 2>/dev/null || true
                up ip link set dev dn42-dummy0 mtu 1420
                up ip addr replace 10.100.0.1/32 dev dn42-dummy0
                up ip addr replace fd00::1/128 dev dn42-dummy0
                up ip link set dev dn42-dummy0 up
                post-down ip link delete dev dn42-dummy0 2>/dev/null || true
            """;

        /// <summary>
        /// Defines the ExtrasHook value used by tests.
        /// </summary>
        private const string ExtrasHook = """
            #!/bin/sh
            # Managed by dn42-daemon
            # Regenerated from the dn42-daemon desired state; do not edit by hand.
            # This hook only adds or replaces owned addresses and the MTU of physical
            # interfaces. Removing addresses is performed by the daemon reconcile loop.
            [ -n "$IFACE" ] || exit 0

            case "$IFACE" in
                eth0)
                    ip link set dev "$IFACE" mtu 1500
                    ip addr replace 10.100.0.1/32 dev "$IFACE"
                    ;;
                *)
                    ;;
            esac

            exit 0
            """;

        /// <summary>
        /// Generates managed stanza for owned virtual interface.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task GeneratesManagedStanzaForOwnedVirtualInterface()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var backend = new IfupdownBackend(new IfupdownScriptedProcessRunner(), environment.Options);

            var result = await backend.ApplyAsync(
                [Dummy(DummyName, 1420, "10.100.0.1/32", "fd00::1/128")],
                PersistenceApplyContext.Default);

            var path = environment.GetStanzaPath(DummyName);
            Assert.True(File.Exists(path));
            Assert.Equal(ExpectedFile(DummyStanza), Normalize(File.ReadAllText(path)));
            Assert.Contains(path, result.WrittenFiles);
            Assert.True(result.Changed);
            Assert.False(result.FallbackRequired);
            Assert.True(result.InterfacesDirectorySourced);

            if (OperatingSystem.IsLinux())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead,
                    File.GetUnixFileMode(path));
            }
        }

        /// <summary>
        /// Omits auto line when auto start disabled.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task OmitsAutoLineWhenAutoStartDisabled()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var backend = new IfupdownBackend(new IfupdownScriptedProcessRunner(), environment.Options);
            var desired = Dummy(DummyName, 1420, "10.100.0.1/32", "fd00::1/128");
            var withoutAuto = new InterfaceDesired
            {
                Id = desired.Id,
                Name = desired.Name,
                Kind = desired.Kind,
                DesiredState = desired.DesiredState,
                AutoStart = false,
                Mtu = desired.Mtu,
                Addresses = desired.Addresses
            };

            await backend.ApplyAsync([withoutAuto], PersistenceApplyContext.Default);

            var content = File.ReadAllText(environment.GetStanzaPath(DummyName));
            Assert.DoesNotContain("auto dn42-dummy0", content, StringComparison.Ordinal);
            Assert.Contains("iface dn42-dummy0 inet manual", content, StringComparison.Ordinal);
        }

        /// <summary>
        /// Generates extras hook for physical interfaces.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task GeneratesExtrasHookForPhysicalInterfaces()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var backend = new IfupdownBackend(new IfupdownScriptedProcessRunner(), environment.Options);

            var result = await backend.ApplyAsync(
                [Physical("eth0", 1500, "10.100.0.1/32")],
                PersistenceApplyContext.Default);

            Assert.True(File.Exists(environment.ExtrasPath));
            Assert.Equal(ExpectedFile(ExtrasHook), Normalize(File.ReadAllText(environment.ExtrasPath)));
            Assert.Contains(environment.ExtrasPath, result.WrittenFiles);
            Assert.False(File.Exists(environment.GetStanzaPath("eth0")));

            if (OperatingSystem.IsLinux())
            {
                Assert.Equal(
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute,
                    File.GetUnixFileMode(environment.ExtrasPath));
            }
        }

        /// <summary>
        /// Refuses to overwrite unmanaged file.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RefusesToOverwriteUnmanagedFile()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var path = environment.GetStanzaPath(DummyName);
            environment.WriteFile(path, "# handwritten configuration\nauto dn42-dummy0\n");
            var backend = new IfupdownBackend(new IfupdownScriptedProcessRunner(), environment.Options);

            await Assert.ThrowsAsync<IfupdownException>(
                () => backend.ApplyAsync([Dummy(DummyName, 1420, "10.100.0.1/32")], PersistenceApplyContext.Default));

            Assert.Equal("# handwritten configuration\nauto dn42-dummy0\n", File.ReadAllText(path));
        }

        /// <summary>
        /// Refuses to remove unmanaged stale file.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RefusesToRemoveUnmanagedStaleFile()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var path = environment.GetStanzaPath("legacy");
            environment.WriteFile(path, "auto dn42-legacy\n");
            var backend = new IfupdownBackend(new IfupdownScriptedProcessRunner(), environment.Options);

            var result = await backend.ApplyAsync([], PersistenceApplyContext.Default);

            Assert.True(File.Exists(path));
            Assert.Empty(result.RemovedFiles);
            Assert.Contains(result.Warnings, warning => warning.Contains("Refusing to remove unmanaged file", StringComparison.Ordinal));
        }

        /// <summary>
        /// Validates scripts and stanzas before commit.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ValidatesScriptsAndStanzasBeforeCommit()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var runner = new IfupdownScriptedProcessRunner();
            var backend = new IfupdownBackend(runner, environment.Options);

            await backend.ApplyAsync(
                [Dummy(DummyName, 1420, "10.100.0.1/32"), Physical("eth0", 1500, "10.100.0.1/32")],
                PersistenceApplyContext.Default);

            var shellCalls = runner.CallsFor("sh");
            var shellCheck = Assert.Single(shellCalls);
            Assert.Equal("-n", shellCheck.Arguments[0]);
            Assert.Contains(".tmp.", shellCheck.Arguments[1], StringComparison.Ordinal);

            var ifupCalls = runner.CallsFor("ifup");
            Assert.Contains(ifupCalls, call => call.Arguments[0] == "--version");
            var stanzaCheck = Assert.Single(
                ifupCalls.Where(call => call.Arguments[0] == "--no-act").ToList());
            Assert.Equal("--no-act", stanzaCheck.Arguments[0]);
            Assert.Equal("-i", stanzaCheck.Arguments[1]);
            Assert.Equal(DummyName, stanzaCheck.Arguments[^1]);
        }

        /// <summary>
        /// Reports fallback when interfaces file is missing.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ReportsFallbackWhenInterfacesFileIsMissing()
        {
            using var environment = new IfupdownTestEnvironment();
            var backend = new IfupdownBackend(new IfupdownScriptedProcessRunner(), environment.Options);

            var result = await backend.ApplyAsync(
                [Dummy(DummyName, 1420, "10.100.0.1/32")],
                PersistenceApplyContext.Default);

            Assert.True(result.FallbackRequired);
            Assert.False(result.InterfacesDirectorySourced);
            Assert.Contains(result.Warnings, warning => warning.Contains("does not exist", StringComparison.Ordinal));
            Assert.True(File.Exists(environment.GetStanzaPath(DummyName)));
        }

        /// <summary>
        /// Reports fallback when interfaces file does not source directory.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ReportsFallbackWhenInterfacesFileDoesNotSourceDirectory()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("auto lo\niface lo inet loopback\n");
            var backend = new IfupdownBackend(new IfupdownScriptedProcessRunner(), environment.Options);

            var result = await backend.ApplyAsync(
                [Dummy(DummyName, 1420, "10.100.0.1/32")],
                PersistenceApplyContext.Default);

            Assert.True(result.FallbackRequired);
            Assert.False(result.InterfacesDirectorySourced);
            Assert.Contains(result.Warnings, warning => warning.Contains("does not source", StringComparison.Ordinal));
        }

        /// <summary>
        /// Removes stanza when interface becomes absent.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RemovesStanzaWhenInterfaceBecomesAbsent()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var backend = new IfupdownBackend(new IfupdownScriptedProcessRunner(), environment.Options);
            var path = environment.GetStanzaPath(DummyName);

            await backend.ApplyAsync([Dummy(DummyName, 1420, "10.100.0.1/32")], PersistenceApplyContext.Default);
            Assert.True(File.Exists(path));

            var absent = new InterfaceDesired
            {
                Id = DummyName,
                Name = DummyName,
                Kind = InterfaceKind.Dummy,
                DesiredState = DesiredPresence.Absent
            };
            var result = await backend.ApplyAsync([absent], PersistenceApplyContext.Default);

            Assert.False(File.Exists(path));
            Assert.Contains(path, result.RemovedFiles);
            Assert.True(result.Changed);
        }

        /// <summary>
        /// Removes extras hook when no physical interfaces remain.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RemovesExtrasHookWhenNoPhysicalInterfacesRemain()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var backend = new IfupdownBackend(new IfupdownScriptedProcessRunner(), environment.Options);

            await backend.ApplyAsync([Physical("eth0", 1500, "10.100.0.1/32")], PersistenceApplyContext.Default);
            Assert.True(File.Exists(environment.ExtrasPath));

            var result = await backend.ApplyAsync([], PersistenceApplyContext.Default);

            Assert.False(File.Exists(environment.ExtrasPath));
            Assert.Contains(environment.ExtrasPath, result.RemovedFiles);
        }

        /// <summary>
        /// Rollback restores previous contents and deletes new files.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RollbackRestoresPreviousContentsAndDeletesNewFiles()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var existingPath = environment.GetStanzaPath(DummyName);
            const string PreviousContent = "# Managed by dn42-daemon\n# previous build\nauto dn42-dummy0\n";
            environment.WriteFile(existingPath, PreviousContent);
            var newPath = environment.GetStanzaPath("dummy1");
            var backend = new IfupdownBackend(new IfupdownScriptedProcessRunner(), environment.Options);

            var result = await backend.ApplyAsync(
                [Dummy(DummyName, 1420, "10.100.0.1/32"), Dummy("dummy1", 1400, "10.100.0.2/32")],
                PersistenceApplyContext.Default);
            Assert.NotEqual(PreviousContent, File.ReadAllText(existingPath));
            Assert.True(File.Exists(newPath));

            var rollback = await backend.RollbackAsync(result.Snapshot);

            Assert.True(rollback.Succeeded);
            Assert.Equal(PreviousContent, File.ReadAllText(existingPath));
            Assert.False(File.Exists(newPath));
            Assert.Contains(existingPath, rollback.RestoredFiles);
            Assert.Contains(newPath, rollback.DeletedFiles);
        }

        /// <summary>
        /// Aborts without writing when ifup validation fails.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task AbortsWithoutWritingWhenIfupValidationFails()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var runner = new IfupdownScriptedProcessRunner(call =>
                call.FileName == "ifup" && call.Arguments.Contains("--no-act")
                    ? IfupdownScriptedProcessRunner.Error("unknown interface")
                    : IfupdownScriptedProcessRunner.Ok());
            var backend = new IfupdownBackend(runner, environment.Options);

            await Assert.ThrowsAsync<IfupdownException>(
                () => backend.ApplyAsync([Dummy(DummyName, 1420, "10.100.0.1/32")], PersistenceApplyContext.Default));

            Assert.False(File.Exists(environment.GetStanzaPath(DummyName)));
            Assert.Empty(Directory.GetFiles(environment.InterfacesDirectory, "*.tmp.*"));
        }

        /// <summary>
        /// Skips ifup validation when ifup is unavailable.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task SkipsIfupValidationWhenIfupIsUnavailable()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var runner = new IfupdownScriptedProcessRunner(call =>
                call.FileName == "ifup"
                    ? throw new Win32Exception(2, "The system cannot find the file specified.")
                    : IfupdownScriptedProcessRunner.Ok());
            var backend = new IfupdownBackend(runner, environment.Options);

            var result = await backend.ApplyAsync(
                [Dummy(DummyName, 1420, "10.100.0.1/32")],
                PersistenceApplyContext.Default);

            Assert.True(File.Exists(environment.GetStanzaPath(DummyName)));
            Assert.Contains(result.Warnings, warning => warning.Contains("not available", StringComparison.Ordinal));
        }

        /// <summary>
        /// Dry run plans without writing.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DryRunPlansWithoutWriting()
        {
            using var environment = new IfupdownTestEnvironment();
            environment.WriteInterfacesFile("source-directory interfaces.d\n");
            var runner = new IfupdownScriptedProcessRunner();
            var backend = new IfupdownBackend(runner, environment.Options);

            var result = await backend.ApplyAsync(
                [Dummy(DummyName, 1420, "10.100.0.1/32")],
                new PersistenceApplyContext { DryRun = true });

            Assert.True(result.Changed);
            Assert.Contains(environment.GetStanzaPath(DummyName), result.WrittenFiles);
            Assert.False(Directory.Exists(environment.InterfacesDirectory));
            Assert.Empty(runner.Calls);
        }

        /// <summary>
        /// Runtime only backend writes no files.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task RuntimeOnlyBackendWritesNoFiles()
        {
            using var environment = new IfupdownTestEnvironment();
            var backend = new RuntimeOnlyBackend();

            var result = await backend.ApplyAsync(
                [Dummy(DummyName, 1420, "10.100.0.1/32"), Physical("eth0", 1500, "10.100.0.1/32")],
                PersistenceApplyContext.Default);
            var rollback = await backend.RollbackAsync(result.Snapshot);

            Assert.Equal("runtime-only", backend.Name);
            Assert.False(result.Changed);
            Assert.NotEmpty(result.Warnings);
            Assert.True(rollback.Succeeded);
            Assert.False(Directory.Exists(environment.InterfacesDirectory));
            Assert.False(Directory.Exists(environment.IfUpDownDirectory));
        }

        /// <summary>
        /// Performs normalize.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting string.</returns>
        private static string Normalize(string value)
        {
            return value.Replace("\r\n", "\n", StringComparison.Ordinal);
        }

        /// <summary>
        /// Performs expected file.
        /// </summary>
        /// <param name="value">The value.</param>
        /// <returns>The resulting string.</returns>
        private static string ExpectedFile(string value)
        {
            return Normalize(value) + "\n";
        }

        /// <summary>
        /// Performs dummy.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="mtu">The mtu.</param>
        /// <param name="addresses">The collection of addresses.</param>
        /// <returns>The computed result.</returns>
        private static InterfaceDesired Dummy(string name, int? mtu, params string[] addresses)
        {
            return new InterfaceDesired
            {
                Id = name,
                Name = name,
                Kind = InterfaceKind.Dummy,
                DesiredState = DesiredPresence.Up,
                AutoStart = true,
                Mtu = mtu,
                Addresses = [.. addresses.Select(static cidr => new InterfaceAddress { Cidr = cidr })]
            };
        }

        /// <summary>
        /// Performs physical.
        /// </summary>
        /// <param name="name">The name.</param>
        /// <param name="mtu">The mtu.</param>
        /// <param name="addresses">The collection of addresses.</param>
        /// <returns>The computed result.</returns>
        private static InterfaceDesired Physical(string name, int? mtu, params string[] addresses)
        {
            return new InterfaceDesired
            {
                Id = name,
                Name = name,
                Kind = InterfaceKind.Physical,
                DesiredState = DesiredPresence.Up,
                AutoStart = true,
                Mtu = mtu,
                Addresses = [.. addresses.Select(static cidr => new InterfaceAddress { Cidr = cidr })]
            };
        }

        /// <summary>
        /// Defines the DummyName value used by tests.
        /// </summary>
        private const string DummyName = "dn42-dummy0";
    }
}
