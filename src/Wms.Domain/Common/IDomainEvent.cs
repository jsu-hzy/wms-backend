namespace Wms.Domain.Common;

/// <summary>
/// 领域事件：表示「本聚合内发生了一件业务上值得关心的事」。
///
/// 为什么需要它：出库域扣完库存后，报表域可能想知道「库存变了」，
/// 但出库域不应该反过来依赖报表域（那就成了双向耦合）。
/// 事件的作用是让发布者不知道谁在听。
///
/// 注意：这里只定义「事件长什么样」，真实投递走 Outbox 表（见 Infrastructure 层），
/// 不在聚合内部直接发消息 —— 否则事务回滚了消息已经发出去了。
/// </summary>
public interface IDomainEvent
{
    /// <summary>事件发生时间（用 DateTimeOffset 而不是 DateTime，避免时区歧义）。</summary>
    DateTimeOffset OccurredAt { get; }
}
