namespace Wms.Domain.MasterData;

/// <summary>
/// 员工与库区的多对多绑定。一人可管多个库区，一个库区有多人。
///
/// 这张表直接决定 PDA 的数据权限："只能看到自己绑定库区的任务"。
/// 如果没有它，按库区派活就只能在代码里写死人员名单。
///
/// 为什么没有 Id 自增主键？
/// 它没有独立身份，(EmployeeId, ZoneId) 本身就是主键。
/// 硬加一个 Id 只会多一个没人用的列和一条没意义的唯一索引。
/// </summary>
public sealed class EmployeeZone
{
    /// <summary>员工。</summary>
    public long EmployeeId { get; private set; }

    /// <summary>库区。</summary>
    public long ZoneId { get; private set; }

    /// <summary>绑定时间。</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>
    /// 建立绑定。属性是 private set，外部只能通过这个方法构造 ——
    /// 否则谁都能拼一个 EmployeeId 对不上的绑定对象塞进集合，
    /// 保存时才发现外键错误。
    /// </summary>
    public static EmployeeZone Create(long employeeId, long zoneId) => new()
    {
        EmployeeId = employeeId,
        ZoneId = zoneId
    };

    /// <summary>导航属性：员工。</summary>
    public Employee? Employee { get; private set; }

    /// <summary>导航属性：库区。</summary>
    public Zone? Zone { get; private set; }
}
