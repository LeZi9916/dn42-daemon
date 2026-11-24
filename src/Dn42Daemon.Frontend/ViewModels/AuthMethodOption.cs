using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed class AuthMethodOption
    {
        private AuthMethodOption(string name, AuthenticationMethod method)
        {
            Name = name;
            Method = method;
        }

        public static IReadOnlyList<AuthMethodOption> All { get; } =
        [
            new AuthMethodOption("PGP 密钥", AuthenticationMethod.OpenPgp),
            new AuthMethodOption("SSH 密钥", AuthenticationMethod.Ssh)
        ];

        public string Name { get; }

        public AuthenticationMethod Method { get; }

        public static AuthMethodOption Find(AuthenticationMethod method)
        {
            return All.FirstOrDefault(option => option.Method == method) ?? All[0];
        }

        public override string ToString()
        {
            return Name;
        }
    }
}
