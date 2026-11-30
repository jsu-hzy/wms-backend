namespace Wms.Application.Inventory;

/// <summary>
/// 库存快照写入口。
///
/// 盘点开始和每日维护都要写快照，差别只在范围：
/// 盘点按指定仓库/库区写，每日维护按整仓写并排除虚拟仓（在途仓不能算进总库存）。
/// 抽成一个入口，避免两套口径各写一遍后逐渐漂移。
/// </summary>
public interface IInventorySnapshotWriter
{
    /// <param name="date">快照日期。</param>
    /// <param name="warehouseId">null = 所有非虚拟仓。</param>
    /// <param name="zoneIds">null = 该仓全部库区；非 null 时只写这些库区（盘点用）。</param>
    /// <param name="cancellationToken">取消令牌。</param>
    /// <returns>本次真正插入的快照行数；已存在的键会跳过。</returns>
    Task<int> WriteAsync(
        DateOnly date,
        long? warehouseId,
        IReadOnlyCollection<long>? zoneIds,
        CancellationToken cancellationToken);
}
