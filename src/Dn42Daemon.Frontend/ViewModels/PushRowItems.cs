using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Frontend.ViewModels
{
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
        /// <param name="message">The message.</param>
        /// <exception cref="ArgumentNullException">Thrown when a required argument is `null`.</exception>
        public ValidationItem(ValidationMessage message)
        {
            ArgumentNullException.ThrowIfNull(message);
            IsError = string.Equals(message.Severity, "Error", StringComparison.OrdinalIgnoreCase);
            SeverityLabel = IsError ? "错误" : "警告";
            Message = message.Message;
            Target = message.Target ?? string.Empty;
        }

        /// <summary>
        /// Gets a value indicating whether error is active.
        /// </summary>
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
        /// Gets or sets the target.
        /// </summary>
        public string Target { get; }

        /// <summary>
        /// Gets a value indicating whether target is available.
        /// </summary>
        public bool HasTarget => !string.IsNullOrWhiteSpace(Target);
    }
}
