using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Daemon.LocalControl
{
    /// <summary>
    /// Represents a request sent over the local control socket.
    /// </summary>
    public sealed class LocalControlRequest
    {
        /// <summary>
        /// Gets or initializes the command name.
        /// </summary>
        public required string Command { get; init; }

        /// <summary>
        /// Gets or initializes the optional operation identifier targeted by the command.
        /// </summary>
        public string? OperationId { get; init; }

        /// <summary>
        /// Gets or initializes the optional generation number targeted by the command.
        /// </summary>
        public long? Generation { get; init; }
    }

    /// <summary>
    /// Represents a response returned by the local control socket.
    /// </summary>
    public sealed class LocalControlResponse
    {
        /// <summary>
        /// Gets or initializes a value indicating whether the command succeeded.
        /// </summary>
        public bool Success { get; init; }

        /// <summary>
        /// Gets or initializes the human-readable status message.
        /// </summary>
        public required string Message { get; init; }

        /// <summary>
        /// Gets or initializes the optional response payload.
        /// </summary>
        public string? Data { get; init; }
    }

    /// <summary>
    /// Provides the source-generated JSON metadata for local control messages.
    /// </summary>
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

    /// <summary>
    /// Exposes the serializer options used for local control messages.
    /// </summary>
    public static class LocalControlJson
    {
        /// <summary>
        /// Gets the JSON serializer options for local control messages.
        /// </summary>
        public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = LocalControlJsonContext.Default,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
    }
}
