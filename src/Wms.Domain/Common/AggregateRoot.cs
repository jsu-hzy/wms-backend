namespace Wms.Domain.Common;

/// <summary>
/// 聚合根：一批必须「一起成立」的对象的入口，也是外部唯一能拿到的引用。
///
/// 通俗理解：单据头 + 单据行是一个聚合。
/// 你不能直接拿到某一行去改数量，必须通过单据头的方法去改 ——
/// 因为「改这一行」可能会影响「整单状态」，只有单据头知道全貌。
///
/// 这条约束是库存准确性的基础：
/// 如果允许任何代码直接 new 一个 PickTaskLine 改数量，
/// 那"已拣数量不能超过需求数量"这类规则就没人执行了。
/// </summary>
public abstract class AggregateRoot : Entity
{
    // 集合表达式 [] 是 C# 12 语法，等价于 new List<IDomainEvent>()
    private readonly List<IDomainEvent> _domainEvents = [];

    /// <summary>
    /// 本聚合在业务操作中产生的事件。由基础设施层在 SaveChanges 前后统一取出，
    /// 与业务数据写入同一个事务（Outbox 模式），避免"数据没落库但事件已发出"。
    /// </summary>
    public IReadOnlyCollection<IDomainEvent> DomainEvents => _domainEvents;

    /// <summary>只允许聚合内部登记事件，外部无法伪造。</summary>
    protected void AddDomainEvent(IDomainEvent domainEvent) => _domainEvents.Add(domainEvent);

    /// <summary>事件被取出投递后清空，防止重复投递。</summary>
    public void ClearDomainEvents() => _domainEvents.Clear();
}
