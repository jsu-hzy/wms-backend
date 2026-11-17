using Wms.Domain.Common;

namespace Wms.Domain.Outbound;

/// <summary>
/// 拣货任务单提交事件。
///
/// 用 record 而不是 class：事件是一次性的数据快照，天然不可变，
/// record 自动提供值相等和 ToString，调试时打印出来一眼能看懂。
///
/// 谁在听这个事件？目前是「要料单状态汇总」和「报表缓存刷新」。
/// 发布者不需要知道有谁在听 —— 这就是解耦的实际收益：
/// 以后要加「通知 WMS 大屏」，只要加一个监听器，不用改拣货代码。
/// </summary>
public sealed record PickTaskSubmittedEvent(
    long PickTaskId,
    string TaskNo,
    long MaterialId,
    decimal PickedQuantity) : IDomainEvent
{
    public DateTimeOffset OccurredAt { get; } = DateTimeOffset.UtcNow;
}
