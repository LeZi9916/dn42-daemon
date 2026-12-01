using Dn42Daemon.Contracts.Models;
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

        return DurableApplyFile.Read(GetPath(operationId!), ApiApplyJsonContext.Default.ApiApplyRecord);
    }

    /// <summary>Admits a new operation before any node side effects and enforces the receipt budget.</summary>
    /// <param name="record">The stable request identity, digest, and outcome if already known.</param>
    /// <exception cref="ApplyException">The journal cannot admit another operation within its budget.</exception>
    /// <exception cref="IOException">The admission could not be persisted.</exception>
    internal void Admit(ApiApplyRecord record)
    {
        const int ReceiptCapacity = 32_768;
        const long ReceiptBudget = 64 * 1024 * 1024;
        if (Directory.Exists(_directory))
        {
            var receipts = new DirectoryInfo(_directory).EnumerateFiles("*.json");
            var count = 0;
            var bytes = 0L;
            foreach (var receipt in receipts)
            {
                bytes += receipt.Length;
                if (++count >= ReceiptCapacity || bytes >= ReceiptBudget)
                {
                    throw new ApplyException("operation_journal_full", "The durable write receipt budget has been reached.");
                }
            }
        }

        Write(record);
    }

    /// <summary>Writes a compact durable admission or outcome atomically.</summary>
    /// <param name="record">The stable request and its outcome.</param>
    /// <exception cref="IOException">The receipt could not be persisted.</exception>
    internal void Write(ApiApplyRecord record)
    {
        if (record.Outcome is { } outcome)
        {
            record = record with
            {
                Outcome = new OperationSnapshot
                {
                    Id = outcome.Id,
                    State = outcome.State,
                    Progress = outcome.Progress,
                    StartedAt = outcome.StartedAt,
                    CompletedAt = outcome.CompletedAt,
                    Error = outcome.Error is { Length: > 512 } error ? error[..512] : outcome.Error,
                    Result = outcome.Result is { } result
                        ? new ApplyResult { OperationId = result.OperationId, Changed = result.Changed, Pending = result.Pending }
                        : null
                }
            };
        }

        DurableApplyFile.Write(GetPath(record.OperationId), record, ApiApplyJsonContext.Default.ApiApplyRecord);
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
