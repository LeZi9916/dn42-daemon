using System.Text.Json.Serialization;

namespace Dn42Daemon.Contracts.Protocol;


/// <summary>
/// Application roles granted to an SSH account.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<TrustRole>))]
public enum TrustRole
{
    /// <summary>Full administrative access.</summary>
    Admin,
    /// <summary>Read-only access.</summary>
    ReadOnly
}
