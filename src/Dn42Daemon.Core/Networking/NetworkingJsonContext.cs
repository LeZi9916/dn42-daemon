using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Core.Networking
{
    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true)]
    [JsonSerializable(typeof(List<IpLinkShowEntry>))]
    [JsonSerializable(typeof(List<IpAddressShowEntry>))]
    [JsonSerializable(typeof(CommitConfirmDocument))]
    [JsonSerializable(typeof(NetworkSnapshot))]
    [JsonSerializable(typeof(NetworkInterfaceSnapshot))]
    [JsonSerializable(typeof(NetworkCommand))]
    [JsonSerializable(typeof(List<NetworkCommand>))]
    [JsonSerializable(typeof(List<NetworkInterfaceSnapshot>))]
    internal sealed partial class NetworkingJsonContext : JsonSerializerContext
    {
    }
}
