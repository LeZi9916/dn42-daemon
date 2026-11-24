using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Frontend.Services;
using System.Text.Json;
using Xunit;

namespace Dn42Daemon.Frontend.Tests
{
    public sealed class AppSettingsTests
    {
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
        }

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
    }
}
