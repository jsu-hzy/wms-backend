namespace Wms.Domain.Common;

/// <summary>Outbox 投递状态，与数据库 CK_OutboxMessage_Status（0..2）一致。</summary>
public enum OutboxMessageStatus : byte
{
    Pending = 0,
    Processed = 1,
    DeadLetter = 2
}

/// <summary>
/// Outbox 事件发件箱：领域事件先和业务数据同事务落库，再由后台 Job 投递。
/// 这样事务回滚时事件不会已经发出去。
/// </summary>
public sealed class OutboxMessage
{
    public long Id { get; private set; }

    public string EventType { get; private set; } = string.Empty;

    public string Payload { get; private set; } = string.Empty;

    public DateTime OccurredAt { get; private set; }

    public OutboxMessageStatus Status { get; private set; } = OutboxMessageStatus.Pending;

    public int RetryCount { get; private set; }

    public DateTime? ProcessedAt { get; private set; }

    public string? LastError { get; private set; }

    private OutboxMessage()
    {
    }

    public static OutboxMessage Create(
        string eventType,
        string payload,
        DateTime occurredAt)
    {
        if (string.IsNullOrWhiteSpace(eventType))
        {
            throw new DomainException("Outbox 事件必须指定类型。");
        }

        if (string.IsNullOrWhiteSpace(payload))
        {
            throw new DomainException("Outbox 事件必须带负载。");
        }

        return new OutboxMessage
        {
            EventType = eventType.Trim(),
            Payload = payload,
            OccurredAt = occurredAt,
            Status = OutboxMessageStatus.Pending
        };
    }

    public void MarkProcessed(DateTime processedAt)
    {
        Status = OutboxMessageStatus.Processed;
        ProcessedAt = processedAt;
        LastError = null;
    }

    public void MarkFailed(string error, DateTime attemptedAt, int maxRetries = 3)
    {
        RetryCount++;
        LastError = error.Length > 1000 ? error[..1000] : error;

        if (RetryCount >= maxRetries)
        {
            Status = OutboxMessageStatus.DeadLetter;
            ProcessedAt = attemptedAt;
        }
    }
}
