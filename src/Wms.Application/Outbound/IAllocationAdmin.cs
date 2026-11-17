namespace Wms.Application.Outbound;

/// <summary>
/// 占用记录的运维接口：发现并清理"有占用、无单据"的孤儿数据。
///
/// 为什么需要它？因为补偿式回滚只能兜住"代码正常抛异常"的情况 ——
/// 进程在分配成功与保存之间崩溃时，占用会留在库里，而没有任何单据认领它。
/// 这批货会一直显示"被占用"，可用量偏小，且对账查不出来（对账只看流水与现存量）。
/// 所以必须有一个主动巡检 + 手工释放的口子。
/// </summary>
public interface IAllocationAdmin
{
    /// <summary>
    /// 列出孤儿占用的来源单号：占用记录存在（占用中），但对应要料单不存在。
    /// </summary>
    Task<IReadOnlyList<OrphanAllocationInfo>> ListOrphansAsync(CancellationToken cancellationToken);

    /// <summary>
    /// 按来源单号释放占用。用于清理孤儿数据，也用于"单据被误删"后的补救。
    /// </summary>
    /// <returns>释放的占用条数。</returns>
    Task<int> ReleaseBySourceNoAsync(string sourceNo, CancellationToken cancellationToken);
}

/// <summary>孤儿占用摘要。</summary>
/// <param name="SourceNo">来源单号。</param>
/// <param name="ActiveAllocations">占用中的记录条数。</param>
/// <param name="TotalQuantity">占用总量。</param>
public sealed record OrphanAllocationInfo(
    string SourceNo,
    int ActiveAllocations,
    decimal TotalQuantity);
