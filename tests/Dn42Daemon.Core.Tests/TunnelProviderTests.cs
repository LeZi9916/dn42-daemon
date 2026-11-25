using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Core.Tunnels;
using System.Globalization;
using Xunit;

namespace Dn42Daemon.Core.Tests
{
    /// <summary>
    /// Contains unit tests for tunnel provider.
    /// </summary>
    public sealed class TunnelProviderTests
    {
        /// <summary>
        /// Stores the s_expectedAddresses value used by tests.
        /// </summary>
        private static readonly string[] s_expectedAddresses = ["10.0.0.1/24", "fd00::1/64"];
        /// <summary>
        /// Stores the s_expectedAllowedIps value used by tests.
        /// </summary>
        private static readonly string[] s_expectedAllowedIps = ["10.0.0.0/24", "fd00::/64"];

        /// <summary>
        /// Wire guard create writes private config and configures link.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task WireGuardCreateWritesPrivateConfigAndConfiguresLink()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner();
            var privateKey = TunnelFakeProcessRunner.Key(1);
            var presharedKey = TunnelFakeProcessRunner.Key(2);
            var peerKey = TunnelFakeProcessRunner.Key(3);
            string? capturedConfig = null;
            string? capturedPath = null;
            UnixFileMode? capturedMode = null;
            var configExistedDuringSetconf = false;

            runner.Handler = command =>
            {
                if (IsLinkShow(command))
                {
                    return TunnelFakeProcessRunner.Fail(1, "Device \"wg0\" does not exist.");
                }

                if (string.Equals(command.FileName, "wg", StringComparison.Ordinal) &&
                    command.Arguments.Count == 3 &&
                    string.Equals(command.Arguments[0], "setconf", StringComparison.Ordinal))
                {
                    capturedPath = command.Arguments[2];
                    configExistedDuringSetconf = File.Exists(capturedPath);
                    capturedConfig = File.ReadAllText(capturedPath);
                    if (!OperatingSystem.IsWindows())
                    {
                        capturedMode = File.GetUnixFileMode(capturedPath);
                    }
                }

                return TunnelFakeProcessRunner.Ok();
            };

            var context = new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path,
                SecretResolver = reference => reference switch
                {
                    "wg_private" => privateKey,
                    "wg_psk" => presharedKey,
                    _ => null
                }
            };

            var provider = new WireGuardTunnelProvider(context);
            var desired = new TunnelDesired
            {
                Id = "wg0",
                Name = "wg0",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Up,
                Mtu = 1420,
                Addresses = ["10.0.0.1/24", "fd00::1/64"],
                WireGuard = new WireGuardSettings
                {
                    ListenPort = 51820,
                    PrivateKeyRef = "wg_private",
                    Peers =
                    [
                        new WireGuardPeer
                        {
                            PublicKey = peerKey,
                            PresharedKeyRef = "wg_psk",
                            Endpoint = "198.51.100.7:51820",
                            AllowedIps = ["10.0.0.0/24"],
                            PersistentKeepalive = 25
                        }
                    ]
                }
            };

            var result = await provider.ApplyAsync(desired, TestContext.Current.CancellationToken);

            Assert.Equal(TunnelApplyOutcome.Created, result.Outcome);
            Assert.False(result.Recreated);
            Assert.Equal("wg0", result.Name);
            Assert.Equal(desired.Addresses, result.Addresses);
            Assert.NotEqual(default(DateTimeOffset), result.AppliedAt);

            Assert.Equal(7, runner.Commands.Count);
            AssertCommand(runner, 0, "ip", "-j", "-d", "link", "show", "dev", "wg0");
            AssertCommand(runner, 1, "ip", "link", "add", "dev", "wg0", "type", "wireguard");
            Assert.Equal("wg", runner.Commands[2].FileName);
            Assert.Equal(new[] { "setconf", "wg0", capturedPath ?? string.Empty }, runner.Commands[2].Arguments);
            AssertCommand(runner, 3, "ip", "addr", "replace", "10.0.0.1/24", "dev", "wg0");
            AssertCommand(runner, 4, "ip", "addr", "replace", "fd00::1/64", "dev", "wg0");
            AssertCommand(runner, 5, "ip", "link", "set", "dev", "wg0", "mtu", "1420");
            AssertCommand(runner, 6, "ip", "link", "set", "dev", "wg0", "up");

            Assert.True(configExistedDuringSetconf);
            Assert.NotNull(capturedPath);
            Assert.NotNull(capturedConfig);
            Assert.Contains("PrivateKey = " + privateKey, capturedConfig!, StringComparison.Ordinal);
            Assert.Contains("PresharedKey = " + presharedKey, capturedConfig!, StringComparison.Ordinal);
            Assert.Contains("ListenPort = 51820", capturedConfig!, StringComparison.Ordinal);
            Assert.Contains("Endpoint = 198.51.100.7:51820", capturedConfig!, StringComparison.Ordinal);
            Assert.Contains("AllowedIPs = 10.0.0.0/24", capturedConfig!, StringComparison.Ordinal);
            Assert.Contains("PersistentKeepalive = 25", capturedConfig!, StringComparison.Ordinal);
            Assert.False(File.Exists(capturedPath));

            if (!OperatingSystem.IsWindows())
            {
                Assert.Equal(
                    (UnixFileMode?)(UnixFileMode.UserRead | UnixFileMode.UserWrite),
                    capturedMode);
            }

            // Secret values must never leak into process arguments.
            Assert.False(runner.AnyArgumentContains(privateKey));
            Assert.False(runner.AnyArgumentContains(presharedKey));
            Assert.Empty(Directory.GetFiles(directory.Path));
        }

        /// <summary>
        /// Wire guard update uses sync conf on existing link.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task WireGuardUpdateUsesSyncConfOnExistingLink()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner
            {
                Handler = command => IsLinkShow(command)
                    ? TunnelFakeProcessRunner.Ok(TunnelFakeProcessRunner.LinkJson("wg0", "wireguard", 1400, true))
                    : TunnelFakeProcessRunner.Ok()
            };

            var provider = new WireGuardTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path,
                SecretResolver = static _ => TunnelFakeProcessRunner.Key(9)
            });

            var desired = new TunnelDesired
            {
                Id = "wg0",
                Name = "wg0",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Up,
                Mtu = 1420,
                Addresses = ["10.0.0.1/24"],
                WireGuard = new WireGuardSettings { ListenPort = 51820, PrivateKeyRef = "wg_private" }
            };

            var result = await provider.ApplyAsync(desired, TestContext.Current.CancellationToken);

            Assert.Equal(TunnelApplyOutcome.Updated, result.Outcome);
            Assert.False(runner.Contains("ip", "link", "add", "dev", "wg0", "type", "wireguard"));
            var sync = runner.Find("wg", "syncconf");
            Assert.Equal("wg0", sync.Arguments[1]);
            Assert.False(File.Exists(sync.Arguments[2]));
            Assert.True(runner.Contains("ip", "link", "set", "dev", "wg0", "mtu", "1420"));
            Assert.True(runner.Contains("ip", "link", "set", "dev", "wg0", "up"));
            Assert.Empty(Directory.GetFiles(directory.Path));
        }

        /// <summary>
        /// Wire guard absent removes existing link.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task WireGuardAbsentRemovesExistingLink()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner
            {
                Handler = command => IsLinkShow(command)
                    ? TunnelFakeProcessRunner.Ok(TunnelFakeProcessRunner.LinkJson("wg0", "wireguard", 1420, true))
                    : TunnelFakeProcessRunner.Ok()
            };

            var provider = new WireGuardTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path
            });

            var desired = new TunnelDesired
            {
                Id = "wg0",
                Name = "wg0",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Absent
            };

            var result = await provider.ApplyAsync(desired, TestContext.Current.CancellationToken);

            Assert.Equal(TunnelApplyOutcome.Deleted, result.Outcome);
            Assert.Equal(2, runner.Commands.Count);
            AssertCommand(runner, 0, "ip", "-j", "-d", "link", "show", "dev", "wg0");
            AssertCommand(runner, 1, "ip", "link", "del", "dev", "wg0");
        }

        /// <summary>
        /// Wire guard absent is no op when link does not exist.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task WireGuardAbsentIsNoOpWhenLinkDoesNotExist()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner
            {
                Handler = _ => TunnelFakeProcessRunner.Fail(1, "Device does not exist.")
            };

            var provider = new WireGuardTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path
            });

            var desired = new TunnelDesired
            {
                Id = "wg0",
                Name = "wg0",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Absent
            };

            var result = await provider.ApplyAsync(desired, TestContext.Current.CancellationToken);

            Assert.Equal(TunnelApplyOutcome.Deleted, result.Outcome);
            Assert.Single(runner.Commands);
            AssertCommand(runner, 0, "ip", "-j", "-d", "link", "show", "dev", "wg0");
        }

        /// <summary>
        /// Wire guard conflict throws unless adoption is enabled.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task WireGuardConflictThrowsUnlessAdoptionIsEnabled()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner
            {
                Handler = command => IsLinkShow(command)
                    ? TunnelFakeProcessRunner.Ok(TunnelFakeProcessRunner.LinkJson("wg0", "gre", 1476, true))
                    : TunnelFakeProcessRunner.Ok()
            };

            var provider = new WireGuardTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path,
                SecretResolver = static _ => TunnelFakeProcessRunner.Key(4)
            });

            var desired = new TunnelDesired
            {
                Id = "wg0",
                Name = "wg0",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Up,
                WireGuard = new WireGuardSettings { ListenPort = 51820, PrivateKeyRef = "wg_private" }
            };

            var conflict = await Assert.ThrowsAsync<TunnelConflictException>(() => provider.ApplyAsync(desired, TestContext.Current.CancellationToken));
            Assert.Equal("wg0", conflict.InterfaceName);
            Assert.Equal(TunnelKind.WireGuard, conflict.ExpectedKind);
            Assert.Equal(TunnelKind.Gre, conflict.ExistingKind);
            Assert.Single(runner.Commands);

            runner.Reset();
            desired = new TunnelDesired
            {
                Id = "wg0",
                Name = "wg0",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Up,
                AdoptExisting = true,
                WireGuard = new WireGuardSettings { ListenPort = 51820, PrivateKeyRef = "wg_private" }
            };

            var result = await provider.ApplyAsync(desired, TestContext.Current.CancellationToken);

            Assert.Equal(TunnelApplyOutcome.Recreated, result.Outcome);
            Assert.True(result.Recreated);
            AssertCommand(runner, 0, "ip", "-j", "-d", "link", "show", "dev", "wg0");
            AssertCommand(runner, 1, "ip", "link", "del", "dev", "wg0");
            AssertCommand(runner, 2, "ip", "link", "add", "dev", "wg0", "type", "wireguard");
            Assert.Equal("setconf", runner.Commands[3].Arguments[0]);
        }

        /// <summary>
        /// Wire guard missing secret fails before running commands.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task WireGuardMissingSecretFailsBeforeRunningCommands()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner();
            var provider = new WireGuardTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path,
                SecretResolver = static _ => null
            });

            var desired = new TunnelDesired
            {
                Id = "wg0",
                Name = "wg0",
                Kind = TunnelKind.WireGuard,
                DesiredState = DesiredPresence.Up,
                WireGuard = new WireGuardSettings { PrivateKeyRef = "wg_private" }
            };

            var exception = await Assert.ThrowsAsync<TunnelConfigurationException>(() => provider.ApplyAsync(desired, TestContext.Current.CancellationToken));

            Assert.Contains("wg_private", exception.Message, StringComparison.Ordinal);
            Assert.Contains("not available", exception.Message, StringComparison.Ordinal);
            Assert.Empty(runner.Commands);
            Assert.Empty(Directory.GetFiles(directory.Path));
        }

        /// <summary>
        /// Gre create builds tunnel command.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task GreCreateBuildsTunnelCommand()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner
            {
                Handler = command => IsLinkShow(command)
                    ? TunnelFakeProcessRunner.Fail(1, "Device does not exist.")
                    : TunnelFakeProcessRunner.Ok()
            };

            var provider = new GreTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path
            });

            var desired = new TunnelDesired
            {
                Id = "gre1",
                Name = "gre1",
                Kind = TunnelKind.Gre,
                DesiredState = DesiredPresence.Up,
                Mtu = 1400,
                Addresses = ["10.20.0.1/30"],
                UnderlayInterface = "eth0",
                Gre = new GreSettings
                {
                    Local = "198.51.100.1",
                    Remote = "198.51.100.2",
                    Ttl = 64,
                    Key = 42
                }
            };

            var result = await provider.ApplyAsync(desired, TestContext.Current.CancellationToken);

            Assert.Equal(TunnelApplyOutcome.Created, result.Outcome);
            Assert.Equal(5, runner.Commands.Count);
            AssertCommand(runner, 0, "ip", "-j", "-d", "link", "show", "dev", "gre1");
            AssertCommand(
                runner,
                1,
                "ip",
                "tunnel",
                "add",
                "gre1",
                "mode",
                "gre",
                "local",
                "198.51.100.1",
                "remote",
                "198.51.100.2",
                "ttl",
                "64",
                "key",
                "42",
                "dev",
                "eth0");
            AssertCommand(runner, 2, "ip", "addr", "replace", "10.20.0.1/30", "dev", "gre1");
            AssertCommand(runner, 3, "ip", "link", "set", "dev", "gre1", "mtu", "1400");
            AssertCommand(runner, 4, "ip", "link", "set", "dev", "gre1", "up");
        }

        /// <summary>
        /// Gre update falls back to recreate when change fails.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task GreUpdateFallsBackToRecreateWhenChangeFails()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner();
            runner.Handler = command =>
            {
                if (IsLinkShow(command))
                {
                    return TunnelFakeProcessRunner.Ok(TunnelFakeProcessRunner.LinkJson("gre1", "gre", 1476, true));
                }

                if (string.Equals(command.FileName, "ip", StringComparison.Ordinal) &&
                    command.Arguments.Count > 1 &&
                    string.Equals(command.Arguments[0], "tunnel", StringComparison.Ordinal) &&
                    string.Equals(command.Arguments[1], "change", StringComparison.Ordinal))
                {
                    return TunnelFakeProcessRunner.Fail(2, "Operation not supported");
                }

                return TunnelFakeProcessRunner.Ok();
            };

            var provider = new GreTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path
            });

            var desired = new TunnelDesired
            {
                Id = "gre1",
                Name = "gre1",
                Kind = TunnelKind.Gre,
                DesiredState = DesiredPresence.Up,
                Addresses = ["10.20.0.1/30"],
                Gre = new GreSettings
                {
                    Local = "198.51.100.1",
                    Remote = "198.51.100.2"
                }
            };

            var result = await provider.ApplyAsync(desired, TestContext.Current.CancellationToken);

            Assert.Equal(TunnelApplyOutcome.Recreated, result.Outcome);
            Assert.True(result.Recreated);
            Assert.Equal("change", runner.Commands[1].Arguments[1]);
            AssertCommand(runner, 2, "ip", "tunnel", "del", "gre1");
            Assert.Equal("add", runner.Commands[3].Arguments[1]);
            Assert.Equal(6, runner.Commands.Count);
        }

        /// <summary>
        /// Ip ip create uses ipip mode.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task IpIpCreateUsesIpipMode()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner
            {
                Handler = command => IsLinkShow(command)
                    ? TunnelFakeProcessRunner.Fail(1, "Device does not exist.")
                    : TunnelFakeProcessRunner.Ok()
            };

            var provider = new IpIpTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path
            });

            var desired = new TunnelDesired
            {
                Id = "ipip0",
                Name = "ipip0",
                Kind = TunnelKind.IpIp,
                DesiredState = DesiredPresence.Up,
                Addresses = ["10.30.0.1/30"],
                IpIp = new IpIpSettings
                {
                    Local = "198.51.100.1",
                    Remote = "198.51.100.3",
                    Ttl = 32
                }
            };

            var result = await provider.ApplyAsync(desired, TestContext.Current.CancellationToken);

            Assert.Equal(TunnelApplyOutcome.Created, result.Outcome);
            AssertCommand(
                runner,
                1,
                "ip",
                "tunnel",
                "add",
                "ipip0",
                "mode",
                "ipip",
                "local",
                "198.51.100.1",
                "remote",
                "198.51.100.3",
                "ttl",
                "32");
        }

        /// <summary>
        /// Invalid desired state fails before running commands.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task InvalidDesiredStateFailsBeforeRunningCommands()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner();
            var provider = new IpIpTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path
            });

            var desired = new TunnelDesired
            {
                Id = "ipip0",
                Name = "ipip0",
                Kind = TunnelKind.IpIp,
                DesiredState = DesiredPresence.Up,
                Addresses = ["not-a-cidr"],
                IpIp = new IpIpSettings
                {
                    Local = "198.51.100.1",
                    Remote = "198.51.100.3"
                }
            };

            await Assert.ThrowsAsync<TunnelConfigurationException>(() => provider.ApplyAsync(desired, TestContext.Current.CancellationToken));
            Assert.Empty(runner.Commands);

            desired = new TunnelDesired
            {
                Id = "ipip0",
                Name = "ipip0",
                Kind = TunnelKind.IpIp,
                DesiredState = DesiredPresence.Up,
                Mtu = 10,
                IpIp = new IpIpSettings
                {
                    Local = "198.51.100.1",
                    Remote = "198.51.100.3"
                }
            };

            await Assert.ThrowsAsync<TunnelConfigurationException>(() => provider.ApplyAsync(desired, TestContext.Current.CancellationToken));
            Assert.Empty(runner.Commands);
        }

        /// <summary>
        /// Read returns wire guard live state.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ReadReturnsWireGuardLiveState()
        {
            using var directory = new TunnelTestDirectory();
            var privateKey = TunnelFakeProcessRunner.Key(5);
            var publicKey = TunnelFakeProcessRunner.Key(6);
            var peerKey = TunnelFakeProcessRunner.Key(7);
            var handshakeSeconds = 1_700_000_000L;

            var runner = new TunnelFakeProcessRunner();
            runner.Handler = command =>
            {
                if (IsLinkShow(command))
                {
                    return TunnelFakeProcessRunner.Ok(TunnelFakeProcessRunner.LinkJson("wg0", "wireguard", 1420, true));
                }

                if (IsAddressShow(command))
                {
                    return TunnelFakeProcessRunner.Ok(
                        TunnelFakeProcessRunner.AddressJson(
                            "wg0",
                            ("10.0.0.1", 24, "global"),
                            ("fe80::1", 64, "link"),
                            ("fd00::1", 64, "global")));
                }

                if (string.Equals(command.FileName, "wg", StringComparison.Ordinal) &&
                    string.Equals(command.Arguments[0], "show", StringComparison.Ordinal))
                {
                    return TunnelFakeProcessRunner.Ok(
                        TunnelFakeProcessRunner.WireGuardDump(
                            privateKey,
                            publicKey,
                            51820,
                            TunnelFakeProcessRunner.WireGuardPeerDump(
                                peerKey,
                                "198.51.100.7:51820",
                                "10.0.0.0/24,fd00::/64",
                                handshakeSeconds,
                                1024,
                                2048)));
                }

                return TunnelFakeProcessRunner.Ok();
            };

            var provider = new WireGuardTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path
            });

            var state = await provider.ReadAsync("wg0", TestContext.Current.CancellationToken);

            Assert.NotNull(state);
            Assert.Equal("wg0", state.Name);
            Assert.Equal(TunnelKind.WireGuard, state.Kind);
            Assert.True(state.Exists);
            Assert.True(state.Up);
            Assert.Equal(1420, state.Mtu);
            Assert.Equal(s_expectedAddresses, state.Addresses);

            var peer = Assert.Single(state.Peers);
            Assert.Equal(peerKey, peer.PublicKey);
            Assert.Equal("198.51.100.7:51820", peer.Endpoint);
            Assert.Equal(s_expectedAllowedIps, peer.AllowedIps);
            Assert.Equal(1024L, peer.TransferRx);
            Assert.Equal(2048L, peer.TransferTx);
            Assert.Equal(
                DateTimeOffset.FromUnixTimeSeconds(handshakeSeconds).UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
                peer.LatestHandshake);
        }

        /// <summary>
        /// Read returns null for missing interface.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task ReadReturnsNullForMissingInterface()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner
            {
                Handler = _ => TunnelFakeProcessRunner.Fail(1, "Device does not exist.")
            };

            var provider = new GreTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path
            });

            var state = await provider.ReadAsync("gre1", TestContext.Current.CancellationToken);

            Assert.Null(state);
            Assert.Single(runner.Commands);
        }

        /// <summary>
        /// Delete refuses to remove foreign interface.
        /// </summary>
        /// <returns>A task that represents the asynchronous operation.</returns>
        [Fact]
        public async Task DeleteRefusesToRemoveForeignInterface()
        {
            using var directory = new TunnelTestDirectory();
            var runner = new TunnelFakeProcessRunner
            {
                Handler = command => IsLinkShow(command)
                    ? TunnelFakeProcessRunner.Ok(TunnelFakeProcessRunner.LinkJson("wg0", "gre", 1476, true))
                    : TunnelFakeProcessRunner.Ok()
            };

            var provider = new WireGuardTunnelProvider(new TunnelContext
            {
                ProcessRunner = runner,
                RuntimeDirectory = directory.Path
            });

            var conflict = await Assert.ThrowsAsync<TunnelConflictException>(() => provider.DeleteAsync("wg0", TestContext.Current.CancellationToken));

            Assert.Equal(TunnelKind.Gre, conflict.ExistingKind);
            Assert.True(runner.Contains("ip", "-j", "-d", "link", "show", "dev", "wg0"));
            Assert.False(runner.Contains("ip", "link", "del", "dev", "wg0"));
        }

        /// <summary>
        /// Registry maps every tunnel kind.
        /// </summary>
        [Fact]
        public void RegistryMapsEveryTunnelKind()
        {
            using var directory = new TunnelTestDirectory();
            var context = new TunnelContext
            {
                ProcessRunner = new TunnelFakeProcessRunner(),
                RuntimeDirectory = directory.Path
            };

            var registry = new TunnelRegistry(context);

            Assert.Equal(new[] { TunnelKind.WireGuard, TunnelKind.Gre, TunnelKind.IpIp }, registry.Kinds);
            Assert.IsType<WireGuardTunnelProvider>(registry.Get(TunnelKind.WireGuard));
            Assert.IsType<GreTunnelProvider>(registry.Get(TunnelKind.Gre));
            Assert.IsType<IpIpTunnelProvider>(registry.Get(TunnelKind.IpIp));
            Assert.Throws<ArgumentOutOfRangeException>(() => registry.Get((TunnelKind)99));
            Assert.True(registry.TryGet(TunnelKind.Gre, out var provider));
            Assert.NotNull(provider);
        }

        /// <summary>
        /// Determines is link show.
        /// </summary>
        /// <param name="command">The command.</param>
        /// <returns>True if the condition is satisfied; otherwise, false.</returns>
        private static bool IsLinkShow(TunnelRecordedCommand command)
        {
            if (!string.Equals(command.FileName, "ip", StringComparison.Ordinal))
            {
                return false;
            }

            var index = 0;
            if (command.Arguments.Count > index && string.Equals(command.Arguments[index], "-j", StringComparison.Ordinal))
            {
                index++;
            }

            if (command.Arguments.Count > index && string.Equals(command.Arguments[index], "-d", StringComparison.Ordinal))
            {
                index++;
            }

            return command.Arguments.Count >= index + 2 &&
                   string.Equals(command.Arguments[index], "link", StringComparison.Ordinal) &&
                   string.Equals(command.Arguments[index + 1], "show", StringComparison.Ordinal);
        }

        /// <summary>
        /// Determines is address show.
        /// </summary>
        /// <param name="command">The command.</param>
        /// <returns>True if the condition is satisfied; otherwise, false.</returns>
        private static bool IsAddressShow(TunnelRecordedCommand command)
        {
            if (!string.Equals(command.FileName, "ip", StringComparison.Ordinal))
            {
                return false;
            }

            var index = command.Arguments.Count > 0 && string.Equals(command.Arguments[0], "-j", StringComparison.Ordinal) ? 1 : 0;
            return command.Arguments.Count >= index + 2 &&
                   string.Equals(command.Arguments[index], "addr", StringComparison.Ordinal) &&
                   string.Equals(command.Arguments[index + 1], "show", StringComparison.Ordinal);
        }
        /// <summary>
        /// Performs assert command.
        /// </summary>
        /// <param name="runner">The runner.</param>
        /// <param name="index">The index.</param>
        /// <param name="fileName">The file name.</param>
        /// <param name="arguments">The collection of arguments.</param>
        private static void AssertCommand(
            TunnelFakeProcessRunner runner,
            int index,
            string fileName,
            params string[] arguments)
        {
            Assert.True(
                index < runner.Commands.Count,
                $"Expected at least {index + 1} commands but found {runner.Commands.Count}.");
            var command = runner.Commands[index];
            Assert.Equal(fileName, command.FileName);
            Assert.Equal(arguments, command.Arguments);
        }
    }
}
