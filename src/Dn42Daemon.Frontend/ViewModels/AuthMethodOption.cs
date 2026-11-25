using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Frontend.ViewModels
{
    /// <summary>
    /// Represents a selectable auth Method option.
    /// </summary>
    public sealed class AuthMethodOption
    {
        /// <summary>
        /// Initializes a new instance of the AuthMethodOption class.
        /// </summary>
        /// <param name="name">The name to use.</param>
        /// <param name="method">The method.</param>
        private AuthMethodOption(string name, AuthenticationMethod method)
        {
            Name = name;
            Method = method;
        }

        /// <summary>
        /// Gets all available options.
        /// </summary>
        public static IReadOnlyList<AuthMethodOption> All { get; } =
        [
            new AuthMethodOption("PGP 密钥", AuthenticationMethod.OpenPgp),
            new AuthMethodOption("SSH 密钥", AuthenticationMethod.Ssh)
        ];

        /// <summary>
        /// Gets or sets the name.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Gets or sets the method.
        /// </summary>
        public AuthenticationMethod Method { get; }

        /// <summary>
        /// Finds the the value.
        /// </summary>
        /// <param name="method">The method.</param>
        /// <returns>The resulting auth Method Option.</returns>
        public static AuthMethodOption Find(AuthenticationMethod method)
        {
            return All.FirstOrDefault(option => option.Method == method) ?? All[0];
        }

        /// <summary>
        /// Returns a string representation of the current object.
        /// </summary>
        /// <returns>A string representation of the current object.</returns>
        public override string ToString()
        {
            return Name;
        }
    }
}
