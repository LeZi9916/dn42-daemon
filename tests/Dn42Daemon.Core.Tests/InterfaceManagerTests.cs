using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Networking;
using Dn42Daemon.Core.Process;
using Xunit;

namespace Dn42Daemon.Core.Tests;

/// <summary>
/// Contains unit tests for interface manager.
/// </summary>
public sealed class InterfaceManagerTests
{
    /// <summary>
    /// Defines the DummyName value used by tests.
    /// </summary>
    private const string DummyName = "dn42-dummy0";

    /// <summary>
    /// Read async parses dummy link and addresses.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ReadAsyncParsesDummyLinkAndAddresses()
    {
        var runner = new InterfaceScriptedProcessRunner(call =>
            call.Arguments.Contains("link")
                ? InterfaceScriptedProcessRunner.Ok(InterfaceJson.DummyLink)
                : InterfaceScriptedProcessRunner.Ok(InterfaceJson.DummyAddress));
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.DummyDesired(DummyName, 1420, "10.100.0.1/32");

        var state = await manager.ReadAsync(desired);

        Assert.True(state.Exists);
        Assert.Equal(InterfaceKind.Dummy, state.Kind);
        Assert.True(state.Up);
        Assert.Equal(1500, state.Mtu);
        Assert.Equal(new[] { "10.100.0.1/32", "fe80::1/64" }, state.Addresses);
        Assert.Equal(new[] { "10.100.0.1/32" }, state.ManagedAddresses);
        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal(new[] { "-j", "-d", "link", "show", "dev", DummyName }, runner.Calls[0].Arguments);
        Assert.Equal(new[] { "-j", "addr", "show", "dev", DummyName }, runner.Calls[1].Arguments);
    }

    /// <summary>
    /// Read async reports missing interface.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ReadAsyncReportsMissingInterface()
    {
        var runner = new InterfaceScriptedProcessRunner(
            _ => InterfaceScriptedProcessRunner.Error(InterfaceJson.MissingInterface));
        var manager = new InterfaceManager(runner);

        var state = await manager.ReadAsync(InterfaceStates.DummyDesired(DummyName, 1420));

        Assert.False(state.Exists);
        Assert.Equal(DummyName, state.Name);
        Assert.Single(runner.Calls);
    }

    /// <summary>
    /// Read async throws for unexpected ip failure.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ReadAsyncThrowsForUnexpectedIpFailure()
    {
        var runner = new InterfaceScriptedProcessRunner(
            _ => InterfaceScriptedProcessRunner.Error("Operation not permitted"));
        var manager = new InterfaceManager(runner);

        var exception = await Assert.ThrowsAsync<NetworkManagementException>(
            () => manager.ReadAsync(InterfaceStates.DummyDesired(DummyName, 1420)));

        Assert.Contains("Operation not permitted", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Verifies that an empty device list retains the missing state of a declared interface.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task ReadAllAsyncReportsMissingInterfacesFromAnEmptyInventory()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok("[]"));
        var manager = new InterfaceManager(runner);

        var state = Assert.Single(await manager.ReadAllAsync([InterfaceStates.DummyDesired(DummyName, 1420)]));

        Assert.False(state.Exists);
        Assert.Equal(DummyName, state.Name);
        Assert.Equal(InterfaceKind.Dummy, state.Kind);
        Assert.Single(runner.Calls);
    }

    /// <summary>
    /// Verifies that a failed or incomplete command cannot be treated as an empty inventory.
    /// </summary>
    /// <param name="exitCode">The exit code returned by the ip executable.</param>
    /// <param name="timedOut">Whether the query exceeded its deadline.</param>
    /// <param name="truncated">Whether the command output was truncated.</param>
    /// <param name="expectedMessage">The message identifying the failure.</param>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Theory]
    [InlineData(1, false, false, "exit code 1")]
    [InlineData(0, true, false, "Timed out")]
    [InlineData(0, false, true, "truncated")]
    public async Task ReadAllAsyncRejectsFailedQueries(
        int exitCode, bool timedOut, bool truncated, string expectedMessage)
    {
        var runner = new InterfaceScriptedProcessRunner(_ => new ProcessResult
        {
            ExitCode = exitCode,
            TimedOut = timedOut,
            OutputTruncated = truncated,
            StandardOutput = "[]"
        });
        var manager = new InterfaceManager(runner);

        var failure = await Assert.ThrowsAsync<NetworkManagementException>(() => manager.ReadAllAsync([]));

        Assert.Contains(expectedMessage, failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Verifies that invalid inventory output is reported as a query failure.
    /// </summary>
    /// <param name="output">The malformed command output.</param>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{}]")]
    [InlineData("""[{"ifname":"eth0"},{"ifname":"eth0"}]""")]
    public async Task ReadAllAsyncRejectsInvalidInventory(string output)
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok(output));
        var manager = new InterfaceManager(runner);

        await Assert.ThrowsAsync<NetworkManagementException>(() => manager.ReadAllAsync([]));
    }

    /// <summary>
    /// Apply creates dummy and configures it.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ApplyCreatesDummyAndConfiguresIt()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.DummyDesired(DummyName, 1420, "10.100.0.1/32", "fd00::1/128");
        var live = InterfaceStates.Missing(DummyName, InterfaceKind.Dummy);

        var result = await manager.ApplyAsync(desired, live, new InterfaceApplyContext());

        Assert.True(result.Changed);
        Assert.Equal(5, runner.Calls.Count);
        Assert.Equal(new[] { "link", "add", "name", DummyName, "type", "dummy" }, runner.Calls[0].Arguments);
        Assert.Equal(new[] { "link", "set", "dev", DummyName, "mtu", "1420" }, runner.Calls[1].Arguments);
        Assert.Equal(new[] { "addr", "add", "10.100.0.1/32", "dev", DummyName }, runner.Calls[2].Arguments);
        Assert.Equal(new[] { "addr", "add", "fd00::1/128", "dev", DummyName }, runner.Calls[3].Arguments);
        Assert.Equal(new[] { "link", "set", "dev", DummyName, "up" }, runner.Calls[4].Arguments);

        Assert.True(result.Changes.LinkCreated);
        Assert.False(result.Changes.LinkDeleted);
        Assert.Equal(1420, result.Changes.MtuAfter);
        Assert.Equal(new[] { "10.100.0.1/32", "fd00::1/128" }, result.Changes.AddressesAdded);
        Assert.True(result.State.Exists);
        Assert.True(result.State.Up);
        Assert.Equal(1420, result.State.Mtu);
        Assert.Equal(new[] { "10.100.0.1/32", "fd00::1/128" }, result.State.Addresses);

        Assert.Single(result.Changes.InverseCommands);
        Assert.Equal(new[] { "link", "delete", "dev", DummyName }, result.Changes.InverseCommands[0].Arguments);
    }

    /// <summary>
    /// Apply is no op when live state matches.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ApplyIsNoOpWhenLiveStateMatches()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.DummyDesired(DummyName, 1420, "10.100.0.1/32");
        var live = InterfaceStates.Dummy(DummyName, 1420, up: true, ["10.100.0.1/32", "fe80::1/64"]);

        var result = await manager.ApplyAsync(desired, live, new InterfaceApplyContext());

        Assert.False(result.Changed);
        Assert.Empty(runner.Calls);
        Assert.Empty(result.Changes.Commands);
        Assert.True(result.State.Exists);
        Assert.True(result.State.Up);
        Assert.Equal(1420, result.State.Mtu);
        Assert.Equal(new[] { "10.100.0.1/32", "fe80::1/64" }, result.State.Addresses);
    }

    /// <summary>
    /// Apply removes stale managed address on dummy.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ApplyRemovesStaleManagedAddressOnDummy()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.DummyDesired(DummyName, 1500, "10.100.0.1/32");
        var live = InterfaceStates.Dummy(DummyName, 1500, up: true, ["10.100.0.1/32", "10.100.0.9/32", "fe80::1/64"]);

        var result = await manager.ApplyAsync(desired, live, new InterfaceApplyContext());

        Assert.True(result.Changed);
        Assert.Single(runner.Calls);
        Assert.Equal(new[] { "addr", "del", "10.100.0.9/32", "dev", DummyName }, runner.Calls[0].Arguments);
        Assert.Equal(new[] { "10.100.0.9/32" }, result.Changes.AddressesRemoved);
        Assert.Equal(new[] { "10.100.0.1/32", "fe80::1/64" }, result.State.Addresses);
    }

    /// <summary>
    /// Physical apply adds owned addresses and mtu.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task PhysicalApplyAddsOwnedAddressesAndMtu()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.PhysicalDesired(
            "eth0",
            1400,
            DesiredPresence.Up,
            adoptExisting: false,
            "10.100.0.1/32",
            "10.100.0.2/32");
        var live = InterfaceStates.Physical("eth0", 1500, up: true, ["10.100.0.1/32"], ["10.100.0.1/32"]);

        var result = await manager.ApplyAsync(desired, live, new InterfaceApplyContext());

        Assert.True(result.Changed);
        Assert.Equal(2, runner.Calls.Count);
        Assert.Equal(new[] { "link", "set", "dev", "eth0", "mtu", "1400" }, runner.Calls[0].Arguments);
        Assert.Equal(new[] { "addr", "add", "10.100.0.2/32", "dev", "eth0" }, runner.Calls[1].Arguments);
        Assert.False(result.Changes.LinkCreated);
        Assert.False(result.Changes.LinkDeleted);
        Assert.Equal(1500, result.Changes.MtuBefore);
        Assert.Equal(1400, result.Changes.MtuAfter);
        Assert.Equal(new[] { "10.100.0.1/32", "10.100.0.2/32" }, result.State.Addresses);
    }

    /// <summary>
    /// Physical apply never removes unowned addresses.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task PhysicalApplyNeverRemovesUnownedAddresses()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.PhysicalDesired(
            "eth0",
            1500,
            DesiredPresence.Up,
            adoptExisting: false,
            "10.100.0.1/32");
        var live = InterfaceStates.Physical(
            "eth0",
            1500,
            up: true,
            ["10.100.0.1/32", "192.168.1.5/24"],
            ["10.100.0.1/32"]);

        var result = await manager.ApplyAsync(desired, live, new InterfaceApplyContext());

        Assert.False(result.Changed);
        Assert.Empty(runner.Calls);
        Assert.Equal(new[] { "10.100.0.1/32", "192.168.1.5/24" }, result.State.Addresses);
    }

    /// <summary>
    /// Physical apply removes previously managed address.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task PhysicalApplyRemovesPreviouslyManagedAddress()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.PhysicalDesired(
            "eth0",
            1500,
            DesiredPresence.Up,
            adoptExisting: false,
            "10.100.0.1/32");
        var live = InterfaceStates.Physical(
            "eth0",
            1500,
            up: true,
            ["10.100.0.1/32", "10.100.0.9/32", "192.168.1.5/24"],
            ["10.100.0.1/32"]);
        var context = new InterfaceApplyContext { PreviouslyManagedAddresses = ["10.100.0.9/32"] };

        var result = await manager.ApplyAsync(desired, live, context);

        Assert.True(result.Changed);
        Assert.Single(runner.Calls);
        Assert.Equal(new[] { "addr", "del", "10.100.0.9/32", "dev", "eth0" }, runner.Calls[0].Arguments);
        Assert.Equal(new[] { "10.100.0.1/32", "192.168.1.5/24" }, result.State.Addresses);
    }

    /// <summary>
    /// Physical interface cannot be created.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task PhysicalInterfaceCannotBeCreated()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.PhysicalDesired("eth9", 1500, DesiredPresence.Up, false, "10.100.0.1/32");
        var live = InterfaceStates.Missing("eth9", InterfaceKind.Physical);

        var exception = await Assert.ThrowsAsync<NetworkManagementException>(
            () => manager.ApplyAsync(desired, live, new InterfaceApplyContext()));

        Assert.Contains("does not exist", exception.Message, StringComparison.Ordinal);
        Assert.Empty(runner.Calls);
    }

    /// <summary>
    /// Unmanaged existing interface requires adoption.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task UnmanagedExistingInterfaceRequiresAdoption()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var live = InterfaceStates.Physical("eth0", 1500, up: true, ["192.168.1.5/24"]);
        var unadopted = InterfaceStates.PhysicalDesired("eth0", 1500, DesiredPresence.Up, false, "10.100.0.1/32");

        var exception = await Assert.ThrowsAsync<NetworkManagementException>(
            () => manager.ApplyAsync(unadopted, live, new InterfaceApplyContext()));
        Assert.Contains("AdoptExisting", exception.Message, StringComparison.Ordinal);

        var adopted = InterfaceStates.PhysicalDesired("eth0", 1500, DesiredPresence.Up, true, "10.100.0.1/32");
        var result = await manager.ApplyAsync(adopted, live, new InterfaceApplyContext());

        Assert.True(result.Changed);
        Assert.Single(runner.Calls);
        Assert.Equal(new[] { "addr", "add", "10.100.0.1/32", "dev", "eth0" }, runner.Calls[0].Arguments);
    }

    /// <summary>
    /// Absent dummy is deleted with recreate inverse.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task AbsentDummyIsDeletedWithRecreateInverse()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.DummyDesired(DummyName, 1420, DesiredPresence.Absent);
        var live = InterfaceStates.Dummy(DummyName, 1420, up: true, ["10.100.0.1/32"]);

        var result = await manager.ApplyAsync(desired, live, new InterfaceApplyContext());

        Assert.True(result.Changed);
        Assert.Single(runner.Calls);
        Assert.Equal(new[] { "link", "delete", "dev", DummyName }, runner.Calls[0].Arguments);
        Assert.True(result.Changes.LinkDeleted);
        Assert.False(result.State.Exists);
        Assert.Empty(result.State.Addresses);

        Assert.Equal(4, result.Changes.InverseCommands.Count);
        Assert.Equal(new[] { "link", "add", "name", DummyName, "type", "dummy" }, result.Changes.InverseCommands[0].Arguments);
        Assert.Equal(new[] { "link", "set", "dev", DummyName, "mtu", "1420" }, result.Changes.InverseCommands[1].Arguments);
        Assert.Equal(new[] { "addr", "add", "10.100.0.1/32", "dev", DummyName }, result.Changes.InverseCommands[2].Arguments);
        Assert.Equal(new[] { "link", "set", "dev", DummyName, "up" }, result.Changes.InverseCommands[3].Arguments);
    }

    /// <summary>
    /// Absent physical only releases owned addresses.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task AbsentPhysicalOnlyReleasesOwnedAddresses()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.PhysicalDesired("eth0", 1500, DesiredPresence.Absent, false);
        var live = InterfaceStates.Physical(
            "eth0",
            1500,
            up: true,
            ["10.100.0.1/32", "192.168.1.5/24"],
            ["10.100.0.1/32"]);

        var result = await manager.ApplyAsync(desired, live, new InterfaceApplyContext());

        Assert.True(result.Changed);
        Assert.Single(runner.Calls);
        Assert.Equal(new[] { "addr", "del", "10.100.0.1/32", "dev", "eth0" }, runner.Calls[0].Arguments);
        Assert.True(result.State.Exists);
        Assert.Equal(new[] { "192.168.1.5/24" }, result.State.Addresses);
    }

    /// <summary>
    /// Down state sets link down.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DownStateSetsLinkDown()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.DummyDesired(DummyName, 1500, DesiredPresence.Down, "10.100.0.1/32");
        var live = InterfaceStates.Dummy(DummyName, 1500, up: true, ["10.100.0.1/32"]);

        var result = await manager.ApplyAsync(desired, live, new InterfaceApplyContext());

        Assert.True(result.Changed);
        Assert.Single(runner.Calls);
        Assert.Equal(new[] { "link", "set", "dev", DummyName, "down" }, runner.Calls[0].Arguments);
        Assert.False(result.State.Up);
        Assert.Equal(new[] { "link", "set", "dev", DummyName, "up" }, result.Changes.InverseCommands[0].Arguments);
    }

    /// <summary>
    /// Dry run records commands without executing.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task DryRunRecordsCommandsWithoutExecuting()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.DummyDesired(DummyName, 1420, "10.100.0.1/32");
        var live = InterfaceStates.Missing(DummyName, InterfaceKind.Dummy);

        var result = await manager.ApplyAsync(
            desired,
            live,
            new InterfaceApplyContext { DryRun = true });

        Assert.Empty(runner.Calls);
        Assert.True(result.Changed);
        Assert.Equal(4, result.Changes.Commands.Count);
        Assert.True(result.State.Exists);
        Assert.Equal(new[] { "10.100.0.1/32" }, result.State.Addresses);
    }

    /// <summary>
    /// Failed command throws with output.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task FailedCommandThrowsWithOutput()
    {
        var runner = new InterfaceScriptedProcessRunner(call =>
            call.Arguments.Contains("addr") && call.Arguments.Contains("add")
                ? InterfaceScriptedProcessRunner.Error("RTNETLINK answers: File exists", 2)
                : InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var desired = InterfaceStates.DummyDesired(DummyName, 1420, "10.100.0.1/32");
        var live = InterfaceStates.Missing(DummyName, InterfaceKind.Dummy);

        var exception = await Assert.ThrowsAsync<NetworkManagementException>(
            () => manager.ApplyAsync(desired, live, new InterfaceApplyContext()));

        Assert.Contains("addr add 10.100.0.1/32", exception.Message, StringComparison.Ordinal);
        Assert.Contains("File exists", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Validation rejects invalid desired state.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task ValidationRejectsInvalidDesiredState()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);
        var live = InterfaceStates.Missing(DummyName, InterfaceKind.Dummy);

        var invalidName = new InterfaceDesired
        {
            Id = "bad",
            Name = "bad name",
            Kind = InterfaceKind.Dummy,
            DesiredState = DesiredPresence.Up
        };
        await Assert.ThrowsAsync<NetworkValidationException>(
            () => manager.ApplyAsync(invalidName, live, new InterfaceApplyContext()));

        var invalidCidr = new InterfaceDesired
        {
            Id = "bad",
            Name = DummyName,
            Kind = InterfaceKind.Dummy,
            DesiredState = DesiredPresence.Up,
            Addresses = [new InterfaceAddress { Cidr = "10.0.0.1" }]
        };
        await Assert.ThrowsAsync<NetworkValidationException>(
            () => manager.ApplyAsync(invalidCidr, live, new InterfaceApplyContext()));

        var invalidMtu = new InterfaceDesired
        {
            Id = "bad",
            Name = DummyName,
            Kind = InterfaceKind.Dummy,
            DesiredState = DesiredPresence.Up,
            Mtu = 100
        };
        await Assert.ThrowsAsync<NetworkValidationException>(
            () => manager.ApplyAsync(invalidMtu, live, new InterfaceApplyContext()));
    }

    /// <summary>
    /// Snapshot captures inverse commands in reverse interface order.
    /// </summary>
    /// <returns>A task that represents the asynchronous operation.</returns>
    [Fact]
    public async Task SnapshotCapturesInverseCommandsInReverseInterfaceOrder()
    {
        var runner = new InterfaceScriptedProcessRunner(_ => InterfaceScriptedProcessRunner.Ok());
        var manager = new InterfaceManager(runner);

        var dummyResult = await manager.ApplyAsync(
            InterfaceStates.DummyDesired(DummyName, 1420, "10.100.0.1/32"),
            InterfaceStates.Missing(DummyName, InterfaceKind.Dummy),
            new InterfaceApplyContext());
        var physicalResult = await manager.ApplyAsync(
            InterfaceStates.PhysicalDesired("eth0", 1400, DesiredPresence.Up, false, "10.200.0.1/32"),
            InterfaceStates.Physical("eth0", 1500, up: true, ["10.200.0.1/32"], ["10.200.0.1/32"]),
            new InterfaceApplyContext());

        var snapshot = NetworkSnapshot.FromChangeSets(
            "op-1",
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            [dummyResult, physicalResult]);

        Assert.Equal(2, snapshot.Interfaces.Count);
        Assert.Equal("eth0", snapshot.Interfaces[0].Name);
        Assert.Equal(DummyName, snapshot.Interfaces[1].Name);
        var commands = snapshot.GetRollbackCommands();
        Assert.Equal(physicalResult.Changes.InverseCommands.Count + dummyResult.Changes.InverseCommands.Count, commands.Count);
        Assert.Equal(new[] { "link", "set", "dev", "eth0", "mtu", "1500" }, commands[0].Arguments);
        Assert.Equal(new[] { "link", "delete", "dev", DummyName }, commands[^1].Arguments);
    }

    /// <summary>
    /// Snapshot without explicit commands restores captured state.
    /// </summary>
    [Fact]
    public void SnapshotWithoutExplicitCommandsRestoresCapturedState()
    {
        var snapshot = new NetworkSnapshot
        {
            Interfaces =
            [
                new NetworkInterfaceSnapshot
                {
                    Name = DummyName,
                    Kind = InterfaceKind.Dummy,
                    Existed = true,
                    Up = true,
                    Mtu = 1420,
                    Addresses = ["10.100.0.1/32"]
                }
            ]
        };

        var commands = snapshot.GetRollbackCommands();

        Assert.Equal(4, commands.Count);
        Assert.Equal(new[] { "link", "add", "name", DummyName, "type", "dummy" }, commands[0].Arguments);
        Assert.Equal(new[] { "link", "set", "dev", DummyName, "mtu", "1420" }, commands[1].Arguments);
        Assert.Equal(new[] { "addr", "replace", "10.100.0.1/32", "dev", DummyName }, commands[2].Arguments);
        Assert.Equal(new[] { "link", "set", "dev", DummyName, "up" }, commands[3].Arguments);
        Assert.True(snapshot.HasRollbackWork);
    }
}
