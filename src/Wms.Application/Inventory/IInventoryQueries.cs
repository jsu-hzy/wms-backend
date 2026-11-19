using Wms.Contracts.Inventory;

namespace Wms.Application.Inventory;

/// <summary>
/// 库存读模型：按余额行列出明细。
///
/// 为什么盘点必须能列出「余额行」而不是聚合后的现存量？
/// 因为过账要按 BalanceId 精确调整某一条余额。
/// 用物料+仓库的汇总数去盘点，盘完根本不知道该调哪一行，
/// 只能靠猜——而库存系统里"猜"就是事故的开始。
/// </summary>
public interface IInventoryQueries
{
    /// <summary>列出余额行，可按仓库与物料筛选。</summary>
    Task<IReadOnlyList<InventoryBalanceDto>> ListBalancesAsync(
        long? warehouseId,
        long? materialId,
        int take,
        CancellationToken cancellationToken);
}

/// <summary>余额行对外形状。</summary>
/// <param name="Id">余额 Id（盘点过账用）。</param>
/// <param name="LabelId">标签。</param>
/// <param name="MaterialId">物料。</param>
/// <param name="WarehouseId">仓库。</param>
/// <param name="ZoneId">库区。</param>
/// <param name="LocationId">货位。</param>
/// <param name="BatchNo">批次号。</param>
/// <param name="Status">库存状态（1 可用 2 待检 3 冻结 4 在途）。</param>
/// <param name="OnHand">现存量。</param>
/// <param name="Allocated">已分配。</param>
/// <param name="Frozen">冻结。</param>
/// <param name="Available">可用量。</param>
/// <param name="ExpiryDate">有效期。</param>
/// <param name="InboundAt">上架时间。</param>
public sealed record InventoryBalanceDto(
    long Id,
    long LabelId,
    long MaterialId,
    long WarehouseId,
    long ZoneId,
    long LocationId,
    string? BatchNo,
    byte Status,
    decimal OnHand,
    decimal Allocated,
    decimal Frozen,
    decimal Available,
    DateOnly? ExpiryDate,
    DateTime InboundAt);
