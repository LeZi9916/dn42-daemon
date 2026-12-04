using Dn42Daemon.Contracts.Models;
using Dn42Daemon.Contracts.Validation;
using Dn42Daemon.Core.Bird;
using System.Globalization;

namespace Dn42Daemon.Frontend.ViewModels;

/// <summary>
/// Represents a plan Operation item.
/// </summary>
public sealed class PlanOperationItem
{
    /// <summary>
    /// Backing field that stores the operation.
    /// </summary>
    private readonly PlanOperation _operation;

    /// <summary>
    /// Initializes a new instance of the PlanOperationItem class.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
    public PlanOperationItem(PlanOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        _operation = operation;
    }

    /// <summary>
    /// Gets or sets the kind Label.
    /// </summary>
    public string KindLabel => _operation.Kind switch
    {
        PlanOperationKind.BlockAdd => "新增块",
        PlanOperationKind.BlockUpdate => "更新块",
        PlanOperationKind.BlockDelete => "删除块",
        PlanOperationKind.AssetAdd => "新增资产",
        PlanOperationKind.AssetUpdate => "更新资产",
        PlanOperationKind.AssetDelete => "删除资产",
        PlanOperationKind.BirdConfUpdate => "更新 bird.conf",
        PlanOperationKind.InterfaceCreate => "创建接口",
        PlanOperationKind.InterfaceUpdate => "更新接口",
        PlanOperationKind.InterfaceDelete => "删除接口",
        PlanOperationKind.TunnelCreate => "创建隧道",
        PlanOperationKind.TunnelUpdate => "更新隧道",
        PlanOperationKind.TunnelDelete => "删除隧道",
        PlanOperationKind.SecretAdd => "新增密钥",
        PlanOperationKind.SecretUpdate => "更新密钥",
        PlanOperationKind.SecretDelete => "删除密钥",
        PlanOperationKind.BirdReload => "重载 BIRD",
        _ => _operation.Kind.ToString()
    };

    /// <summary>
    /// Gets or sets the target.
    /// </summary>
    public string Target => _operation.Target;

    /// <summary>
    /// Gets or sets the description.
    /// </summary>
    public string Description => _operation.Description;

    /// <summary>
    /// Gets a value indicating whether destructive is active.
    /// </summary>
    public bool IsDestructive => _operation.Destructive;

    /// <summary>
    /// Gets or sets the destructive Label.
    /// </summary>
    public string DestructiveLabel => _operation.Destructive ? "破坏性" : string.Empty;
}

/// <summary>
/// Represents a validation item.
/// </summary>
public sealed class ValidationItem
{
    /// <summary>
    /// Initializes a new instance of the ValidationItem class.
    /// </summary>
    /// <param name="message">The validation diagnostic, including any source block location.</param>
    /// <param name="blockTitles">The submitted project's block titles, indexed by block ID.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message"/> is null.</exception>
    public ValidationItem(ValidationMessage message, IReadOnlyDictionary<string, string>? blockTitles = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        IsError = string.Equals(message.Severity, "Error", StringComparison.OrdinalIgnoreCase);
        SeverityLabel = IsError ? "错误" : "警告";
        Message = message.Message;
        Target = message.Target ?? string.Empty;
        var separator = Target.IndexOf(':');
        if (separator <= 0 || !PathRules.IsValidBlockId(Target[..separator]))
        {
            return;
        }

        var coordinates = Target.AsSpan(separator + 1);
        var columnSeparator = coordinates.IndexOf(':');
        var lineText = columnSeparator < 0 ? coordinates : coordinates[..columnSeparator];
        if (!int.TryParse(lineText, NumberStyles.None, CultureInfo.InvariantCulture, out var line) || line < 1)
        {
            return;
        }

        var byteColumn = BirdDiagnosticLocation.Parse(message.Message)?.ByteColumn;
        if (columnSeparator >= 0)
        {
            byteColumn = int.TryParse(coordinates[(columnSeparator + 1)..], NumberStyles.None,
                CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;
        }

        var blockId = Target[..separator];
        BlockLocation = (blockId, line, byteColumn);
        var title = blockTitles?.GetValueOrDefault(blockId);
        var label = string.IsNullOrWhiteSpace(title) || title == blockId ? blockId : $"{title}（{blockId}）";
        Target = FormattableString.Invariant($"配置块 {label} · 第 {line} 行");
    }

    /// <summary>Gets the block ID, one-based line, and optional UTF-8 byte column for the editor.</summary>
    internal (string BlockId, int Line, int? ByteColumn)? BlockLocation { get; }

    /// <summary>Gets the tooltip for errors that can be opened in an editor.</summary>
    public string? EditorHint => IsError && BlockLocation.HasValue ? "双击打开配置块并跳转到出错行" : null;

    /// <summary>Gets whether this diagnostic is an error.</summary>
    public bool IsError { get; }

    /// <summary>
    /// Gets or sets the severity Label.
    /// </summary>
    public string SeverityLabel { get; }

    /// <summary>
    /// Gets or sets the message.
    /// </summary>
    public string Message { get; }

    /// <summary>
    /// Gets the source block location or the fallback diagnostic target.
    /// </summary>
    public string Target { get; }

    /// <summary>
    /// Gets a value indicating whether target is available.
    /// </summary>
    public bool HasTarget => !string.IsNullOrWhiteSpace(Target);
}
