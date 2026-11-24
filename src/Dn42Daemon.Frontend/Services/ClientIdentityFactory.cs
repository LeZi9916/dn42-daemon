using Dn42Daemon.Client;
using Dn42Daemon.Contracts.Protocol;
using Dn42Daemon.Security.Processes;
using Dn42Daemon.Security.Ssh;

namespace Dn42Daemon.Frontend.Services
{
    /// <summary>
    /// Creates the client identity used to authenticate against a daemon. PGP identities read the
    /// armored secret key from <see cref="ConnectionProfileModel.AdminSecretKeyPath"/>; SSH identities
    /// hand the private key path to <c>ssh-keygen</c>. The passphrase is a transient argument and is
    /// never stored here; clearing it is the caller's responsibility.
    /// </summary>
    public static class ClientIdentityFactory
    {
        /// <summary>
        /// Creates the identity or throws when the profile is incomplete or the key material cannot
        /// be loaded.
        /// </summary>
        public static IClientIdentity Create(
            ConnectionProfileModel profile,
            string? passphrase,
            ISshKeygenService? sshKeygenService = null)
        {
            ArgumentNullException.ThrowIfNull(profile);
            var error = Validate(profile);
            if (error is not null)
            {
                throw new ArgumentException(error, nameof(profile));
            }

            if (profile.AuthenticationMethod == AuthenticationMethod.Ssh)
            {
                return new SshClientIdentity(
                    sshKeygenService ?? new SshKeygenService(new ExternalProcessRunner()),
                    profile.SshPrincipal.Trim(),
                    profile.SshPrivateKeyPath.Trim());
            }

            var armored = File.ReadAllText(profile.AdminSecretKeyPath.Trim());
            return OpenPgpClientIdentity.Import(armored, passphrase ?? string.Empty);
        }

        /// <summary>
        /// Non-throwing variant used by view models. The returned error is already user facing.
        /// </summary>
        public static bool TryCreate(
            ConnectionProfileModel profile,
            string? passphrase,
            out IClientIdentity? identity,
            out string? error,
            ISshKeygenService? sshKeygenService = null)
        {
            identity = null;
            error = null;
            if (profile is null)
            {
                error = "连接配置不能为空。";
                return false;
            }

            error = Validate(profile);
            if (error is not null)
            {
                return false;
            }

            try
            {
                identity = Create(profile, passphrase, sshKeygenService);
                return true;
            }
            catch (Exception exception)
            {
                error = ConnectionErrors.Describe(exception);
                return false;
            }
        }

        /// <summary>
        /// Validates the fields required by the selected authentication method. Returns <c>null</c>
        /// when the profile can be turned into an identity.
        /// </summary>
        public static string? Validate(ConnectionProfileModel profile)
        {
            ArgumentNullException.ThrowIfNull(profile);

            if (!Enum.IsDefined(profile.AuthenticationMethod))
            {
                return "认证方式无效，请选择 PGP 或 SSH。";
            }

            if (profile.AuthenticationMethod == AuthenticationMethod.Ssh)
            {
                if (string.IsNullOrWhiteSpace(profile.SshPrincipal))
                {
                    return "SSH 认证需要填写 principal。";
                }

                if (string.IsNullOrWhiteSpace(profile.SshPrivateKeyPath))
                {
                    return "未配置客户端 SSH 私钥文件路径。";
                }

                if (!File.Exists(profile.SshPrivateKeyPath.Trim()))
                {
                    return "SSH 私钥文件不存在：" + profile.SshPrivateKeyPath.Trim() + "。";
                }

                return null;
            }

            if (string.IsNullOrWhiteSpace(profile.AdminSecretKeyPath))
            {
                return "未配置客户端 PGP 私钥文件路径。";
            }

            if (!File.Exists(profile.AdminSecretKeyPath.Trim()))
            {
                return "PGP 私钥文件不存在：" + profile.AdminSecretKeyPath.Trim() + "。";
            }

            return null;
        }
    }
}
