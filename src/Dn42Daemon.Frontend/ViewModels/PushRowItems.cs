using Dn42Daemon.Contracts.Models;

namespace Dn42Daemon.Frontend.ViewModels
{
    public sealed class PlanOperationItem
    {
        private readonly PlanOperation _operation;

        public PlanOperationItem(PlanOperation operation)
        {
            ArgumentNullException.ThrowIfNull(operation);
            _operation = operation;
        }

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

        public string Target => _operation.Target;

        public string Description => _operation.Description;

        public bool IsDestructive => _operation.Destructive;

        public string DestructiveLabel => _operation.Destructive ? "破坏性" : string.Empty;
    }

    public sealed class ValidationItem
    {
        public ValidationItem(ValidationMessage message)
        {
            ArgumentNullException.ThrowIfNull(message);
            IsError = string.Equals(message.Severity, "Error", StringComparison.OrdinalIgnoreCase);
            SeverityLabel = IsError ? "错误" : "警告";
            Message = message.Message;
            Target = message.Target ?? string.Empty;
        }

        public bool IsError { get; }

        public string SeverityLabel { get; }

        public string Message { get; }

        public string Target { get; }

        public bool HasTarget => !string.IsNullOrWhiteSpace(Target);
    }
}
