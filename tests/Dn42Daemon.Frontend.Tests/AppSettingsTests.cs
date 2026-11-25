using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    /// <summary>
    /// Contains unit tests for app settings.
    /// </summary>
    public sealed class AppSettingsTests
    {
        /// <summary>
        /// Normalize trims default connection settings and repairs invalid auth method.
        /// </summary>
        [Fact]
        public void NormalizeTrimsDefaultConnectionSettingsAndRepairsInvalidAuthMethod()
        {
            var settings = new AppSettings
            {
                DefaultAuthenticationMethod = (AuthenticationMethod)42,
                DefaultPgpSecretKeyPath = "  C:\\keys\\admin.asc  ",
                DefaultSshPrivateKeyPath = "\t",
                DefaultSshPrincipal = "  lezi@dn42  "
            };

            settings.Normalize();

            Assert.Equal(AuthenticationMethod.OpenPgp, settings.DefaultAuthenticationMethod);
            Assert.Equal("C:\\keys\\admin.asc", settings.DefaultPgpSecretKeyPath);
            Assert.Equal(string.Empty, settings.DefaultSshPrivateKeyPath);
            Assert.Equal("lezi@dn42", settings.DefaultSshPrincipal);
        }

        /// <summary>
        /// Old settings json without default connection fields still loads.
        /// </summary>
        [Fact]
        public void OldSettingsJsonWithoutDefaultConnectionFieldsStillLoads()
        {
            const string json = """
                {
                  "ProjectRoot": "C:\\projects\\dn42",
                  "RefsRoot": "C:\\refs",
                  "BirdRoot": "/etc/bird",
                  "AutoLoad": false,
                  "Theme": "Dark"
                }
                """;

            var settings = JsonSerializer.Deserialize<AppSettings>(json);
            Assert.NotNull(settings);
            settings!.Normalize();

            Assert.Equal(AuthenticationMethod.OpenPgp, settings.DefaultAuthenticationMethod);
            Assert.Equal(string.Empty, settings.DefaultPgpSecretKeyPath);
            Assert.Equal(string.Empty, settings.DefaultSshPrivateKeyPath);
            Assert.Equal(string.Empty, settings.DefaultSshPrincipal);
            Assert.Equal(AppSettings.ThemeDark, settings.Theme);
            Assert.False(settings.AutoLoad);
            Assert.Empty(settings.NodeListColumns);
        }

        /// <summary>
        /// Node list columns are normalized.
        /// </summary>
        [Fact]
        public void NodeListColumnsAreNormalized()
        {
            var settings = new AppSettings
            {
                NodeListColumns =
                [
                    new NodeListColumnSetting { Id = "ipv6", Header = "IPv6", Width = 0, IsVisible = false },
                    new NodeListColumnSetting { Id = "  ", Header = "bad" },
                    new NodeListColumnSetting { Id = "ipv6", Header = "duplicate" },
                    new NodeListColumnSetting
                    {
                        Id = "custom:abc12345",
                        Header = "  节点地址  ",
                        Width = 9999,
                        Template = "  {{OWNIP}}  "
                    },
                    new NodeListColumnSetting
                    {
                        Id = "custom:def67890",
                        Header = string.Empty,
                        Width = double.NaN,
                        Template = "{{NODE_ID}}"
                    }
                ]
            };

            settings.Normalize();

            Assert.Equal(3, settings.NodeListColumns.Count);
            var ipv6 = settings.NodeListColumns[0];
            Assert.Equal("ipv6", ipv6.Id);
            Assert.False(ipv6.IsVisible);
            Assert.Equal(0, ipv6.Width);

            var firstCustom = settings.NodeListColumns[1];
            Assert.Equal("节点地址", firstCustom.Header);
            Assert.Equal(NodeListColumnSetting.MaxWidth, firstCustom.Width);
            Assert.Equal("{{OWNIP}}", firstCustom.Template);

            var secondCustom = settings.NodeListColumns[2];
            Assert.Equal("自定义 2", secondCustom.Header);
            Assert.Equal(NodeListColumnSetting.DefaultCustomWidth, secondCustom.Width);
        }

        /// <summary>
        /// Node list columns round trip.
        /// </summary>
        [Fact]
        public void NodeListColumnsRoundTrip()
        {
            var settings = new AppSettings
            {
                NodeListColumns =
                [
                    new NodeListColumnSetting
                    {
                        Id = "custom:1234abcd",
                        Header = "节点 IP",
                        Width = 180,
                        IsVisible = true,
                        Template = "{{OWNIP}}"
                    }
                ]
            };

            var json = JsonSerializer.Serialize(settings);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json);
            Assert.NotNull(loaded);
            loaded!.Normalize();

            var column = Assert.Single(loaded.NodeListColumns);
            Assert.Equal("custom:1234abcd", column.Id);
            Assert.Equal("节点 IP", column.Header);
            Assert.Equal(180, column.Width);
            Assert.Equal("{{OWNIP}}", column.Template);
        }

        /// <summary>
        /// Default connection fields round trip.
        /// </summary>
        [Fact]
        public void DefaultConnectionFieldsRoundTrip()
        {
            var settings = new AppSettings
            {
                DefaultAuthenticationMethod = AuthenticationMethod.Ssh,
                DefaultPgpSecretKeyPath = @"C:\keys\admin.asc",
                DefaultSshPrivateKeyPath = @"C:\keys\id_ed25519",
                DefaultSshPrincipal = "lezi@dn42"
            };

            var json = JsonSerializer.Serialize(settings);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json);
            Assert.NotNull(loaded);
            loaded!.Normalize();

            Assert.Equal(AuthenticationMethod.Ssh, loaded.DefaultAuthenticationMethod);
            Assert.Equal(@"C:\keys\admin.asc", loaded.DefaultPgpSecretKeyPath);
            Assert.Equal(@"C:\keys\id_ed25519", loaded.DefaultSshPrivateKeyPath);
            Assert.Equal("lezi@dn42", loaded.DefaultSshPrincipal);
        }

        /// <summary>
        /// Node list name column width is normalized and round trips.
        /// </summary>
        [Fact]
        public void NodeListNameColumnWidthIsNormalizedAndRoundTrips()
        {
            Assert.Equal(
                NodeListColumnSetting.DefaultNameColumnWidth,
                AppSettings.NormalizeNameColumnWidth(0));
            Assert.Equal(
                NodeListColumnSetting.DefaultNameColumnWidth,
                AppSettings.NormalizeNameColumnWidth(double.NaN));
            Assert.Equal(
                NodeListColumnSetting.MinNameColumnWidth,
                AppSettings.NormalizeNameColumnWidth(10));
            Assert.Equal(
                NodeListColumnSetting.MaxNameColumnWidth,
                AppSettings.NormalizeNameColumnWidth(5000));

            var settings = new AppSettings { NodeListNameColumnWidth = 260 };
            var json = JsonSerializer.Serialize(settings);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json);
            Assert.NotNull(loaded);
            loaded!.Normalize();

            Assert.Equal(260, loaded.NodeListNameColumnWidth);
        }
    }
}
