using Dn42Daemon.Contracts.Models;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Dn42Daemon.Daemon.Apply;

/// <summary>
/// Records API apply admission and its latest durable outcome without storing a manifest or its secrets.
/// </summary>
internal sealed class ApiApplyJournal(string storageRoot)
{
    /// <summary>Stores apply attempt records by their validated identifier.</summary>
    private readonly string _directory = Path.Combine(storageRoot, "apply-operations");

    /// <summary>Checks whether an operation ID is a canonical opaque identifier.</summary>
    /// <param name="value">Operation ID supplied by the caller.</param>
    /// <returns>Whether the ID may identify an apply journal file.</returns>
    internal static bool IsOperationId(string? value)
    {
        return Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty && id.ToString("N") == value;
    }

    /// <summary>Reads the durable record for an operation.</summary>
    /// <param name="operationId">Identifier of the operation.</param>
    /// <returns>The durable record or null when it does not exist.</returns>
    internal ApiApplyRecord? Read(string? operationId)
    {
        if (!IsOperationId(operationId))
        {
            return null;
        }

        try
        {
            using var stream = File.OpenRead(GetPath(operationId!));
            return JsonSerializer.Deserialize(stream, ApiApplyJsonContext.Default.ApiApplyRecord)
                ?? throw new InvalidDataException("An apply journal entry is empty.");
        }
        catch (IOException exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Atomically writes the admission record or a later outcome under a private directory.</summary>
    /// <param name="record">Operation record and its current outcome.</param>
    internal void Write(ApiApplyRecord record)
    {
        if (OperatingSystem.IsLinux())
        {
            Directory.CreateDirectory(_directory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        else
        {
            Directory.CreateDirectory(_directory);
        }

        var path = GetPath(record.OperationId);
        var temporary = path + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            if (OperatingSystem.IsLinux())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            using (var stream = new FileStream(temporary, options))
            {
                JsonSerializer.Serialize(stream, record, ApiApplyJsonContext.Default.ApiApplyRecord);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Gets the path to a validated operation ID's record.</summary>
    /// <param name="operationId">Canonical operation ID.</param>
    /// <returns>The path of the journal document.</returns>
    private string GetPath(string operationId)
    {
        return Path.Combine(_directory, operationId + ".json");
    }
}

/// <summary>Represents the durable admission and disposition of one SSH API operation.</summary>
internal sealed record ApiApplyRecord
{
    /// <summary>Gets the stable operation ID supplied by the caller.</summary>
    public required string OperationId { get; init; }

    /// <summary>Gets the authenticated operation owner.</summary>
    public required string Actor { get; init; }

    /// <summary>Gets the digest of the original request for duplicate detection.</summary>
    public required string RequestDigest { get; init; }

    /// <summary>Gets the time the operation was admitted.</summary>
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>Gets the last durable result, when the apply reached a result.</summary>
    public OperationSnapshot? Outcome { get; init; }
}

/// <summary>Provides source-generated serialization for apply journal records.</summary>
[JsonSerializable(typeof(ApiApplyRecord))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class ApiApplyJsonContext : JsonSerializerContext
{
}
