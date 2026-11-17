namespace Wms.Domain.Common;

/// <summary>
/// 实体基类：有唯一标识、且「标识相同就是同一个东西」的对象。
///
/// 举个反例帮助理解：如果只按字段比较，那么
/// 「拣货数量是 10 的任务单」和另一张「拣货数量也是 10 的任务单」会被判成同一个，
/// 这在业务上显然是错的 —— 它们是两张不同的单。所以实体比的是 Id。
/// </summary>
public abstract class Entity
{
    /// <summary>
    /// 数据库自增主键。新建对象时是 0，保存到数据库后才有值。
    /// 用 long 而不是 Guid：自增主键在 SQL Server 上索引更小、写入更顺序，
    /// 单据表动辄上亿行时这个差别不小。
    /// </summary>
    public long Id { get; protected set; }

    /// <summary>
    /// Id 为 0 表示「还没入库」，此时两个对象一律视为不相等，
    /// 否则两张刚 new 出来的新单据会被误判成同一张。
    /// </summary>
    public override bool Equals(object? obj)
    {
        if (obj is not Entity other)
        {
            return false;
        }

        // 类型必须完全一致：子类和父类即使 Id 相同也不是同一个东西
        if (other.GetType() != GetType())
        {
            return false;
        }

        return Id != 0 && Id == other.Id;
    }

    public override int GetHashCode() => HashCode.Combine(GetType(), Id);
}
