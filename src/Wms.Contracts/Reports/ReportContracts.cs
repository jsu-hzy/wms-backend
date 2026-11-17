namespace Wms.Contracts.Reports;

/// <summary>库存现存量报表行（来自 vw_InventoryOnHand）。</summary>
/// <param name="MaterialId">物料。</param>
/// <param name="WarehouseId">仓库。</param>
/// <param name="Status">库存状态。</param>
/// <param name="OnHand">现存量。</param>
/// <param name="Allocated">分配量。</param>
/// <param name="Frozen">冻结量。</param>
/// <param name="Available">可用量（视图里已算好）。</param>
/// <param name="LocationCount">涉及货位数。</param>
/// <param name="LabelCount">涉及标签数。</param>
public sealed record InventoryOnHandRow(
    long MaterialId,
    long WarehouseId,
    byte Status,
    decimal OnHand,
    decimal Allocated,
    decimal Frozen,
    decimal Available,
    int LocationCount,
    int LabelCount);

/// <summary>库存流水日报行（来自 vw_InventoryTransactionDaily）。</summary>
/// <param name="OccurDate">日期。</param>
/// <param name="MaterialId">物料。</param>
/// <param name="WarehouseId">仓库。</param>
/// <param name="MoveType">变动类型。</param>
/// <param name="QuantityDelta">净变动量（正入负出）。</param>
/// <param name="TransactionCount">流水笔数。</param>
public sealed record InventoryDailyRow(
    DateTime OccurDate,
    long MaterialId,
    long WarehouseId,
    byte MoveType,
    decimal QuantityDelta,
    int TransactionCount);

/// <summary>拣货任务进度行（来自 vw_PickTaskProgress）。</summary>
/// <param name="ZoneId">库区。</param>
/// <param name="Status">任务状态。</param>
/// <param name="TaskCount">任务数。</param>
/// <param name="RequiredQuantity">需求合计。</param>
/// <param name="PickedQuantity">已拣合计。</param>
/// <param name="CompletionRate">完成率（0~1）。</param>
public sealed record PickProgressRow(
    long ZoneId,
    byte Status,
    int TaskCount,
    decimal RequiredQuantity,
    decimal PickedQuantity,
    decimal CompletionRate);
