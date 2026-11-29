namespace Wms.Domain.Inventory;

/// <summary>审计动作类型，与数据库 CK_AuditLog_ActionType（1..3）一致。</summary>
public enum AuditActionType : byte
{
    Insert = 1,
    Update = 2,
    Delete = 3
}

/// <summary>
/// 审计日志：回答"谁在什么时候改了哪个单据的哪个字段"。
/// 只增不改，所以不继承 AuditedEntity。
/// </summary>
public sealed class AuditLog
{
    public long Id { get; private set; }

    public string EntityName { get; private set; } = string.Empty;

    public string EntityId { get; private set; } = string.Empty;

    public AuditActionType ActionType { get; private set; }

    public string? OldValue { get; private set; }

    public string? NewValue { get; private set; }

    public long? OperatorId { get; private set; }

    public string? OperatorName { get; private set; }

    public string? IpAddress { get; private set; }

    public DateTime OccurredAt { get; private set; }

    private AuditLog()
    {
    }

    public static AuditLog Create(
        string entityName,
        string entityId,
        AuditActionType actionType,
        string? oldValue,
        string? newValue,
        long? operatorId,
        string? operatorName,
        string? ipAddress,
        DateTime occurredAt)
    {
        if (string.IsNullOrWhiteSpace(entityName) || string.IsNullOrWhiteSpace(entityId))
        {
            throw new Common.DomainException("审计日志必须指定实体与主键。");
        }

        return new AuditLog
        {
            EntityName = entityName.Trim(),
            EntityId = entityId.Trim(),
            ActionType = actionType,
            OldValue = oldValue,
            NewValue = newValue,
            OperatorId = operatorId,
            OperatorName = string.IsNullOrWhiteSpace(operatorName) ? null : operatorName.Trim(),
            IpAddress = ipAddress,
            OccurredAt = occurredAt
        };
    }
}
