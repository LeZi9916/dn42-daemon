using Dn42Daemon.Contracts.Protocol;

namespace Dn42Daemon.Client
{
    public interface IClientIdentity
    {
        AuthenticationMethod Method { get; }

        string Identity { get; }

        Task<byte[]> SignAsync(byte[] data, CancellationToken cancellationToken);

        Task<byte[]> EncryptSessionKeyAsync(
            byte[] plaintext,
            string nodePublicKeyArmored,
            CancellationToken cancellationToken);
    }
}
