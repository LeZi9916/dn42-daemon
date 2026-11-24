using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Daemon.LocalControl
{
    public sealed class LocalControlRequest
    {
        public required string Command { get; init; }

        public string? OperationId { get; init; }

        public long? Generation { get; init; }
    }

    public sealed class LocalControlResponse
    {
        public bool Success { get; init; }

        public required string Message { get; init; }

        public string? Data { get; init; }
    }

    [JsonSourceGenerationOptions(
        PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = false)]
    [JsonSerializable(typeof(LocalControlRequest))]
    [JsonSerializable(typeof(LocalControlResponse))]
    public partial class LocalControlJsonContext : JsonSerializerContext
    {
    }

    public static class LocalControlJson
    {
        public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = LocalControlJsonContext.Default,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
    }
}
