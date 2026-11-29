namespace Wms.Contracts.Inventory;

/// <summary>
/// 收货入库请求（由入库域发起，库存域执行）。
///
/// 为什么请求里带的是 <see cref="LabelCode"/> 而不是 LabelId？
/// 因为入库域不该知道标签自增 Id —— 那是库存域的内部标识。
/// 用业务编码（收货单号-行号）沟通，两个域之间只依赖"标签码"这一个约定，
/// 库存域内部怎么生成 Id 与入库域无关。
/// </summary>
/// <param name="LabelCode">标签码，约定为「收货单号-行号」。</param>
/// <param name="MaterialId">物料。</param>
/// <param name="UnitCode">单位。</param>
/// <param name="Quantity">入库数量。</param>
/// <param name="WarehouseId">仓库。</param>
/// <param name="BatchNo">批次号。</param>
/// <param name="ProductionDate">生产日期。</param>
/// <param name="ExpiryDate">有效期。</param>
/// <param name="SupplierId">供应商。</param>
/// <param name="SourceType">来源类型（1 采购 2 生产 3 退货）。</param>
/// <param name="SourceNo">来源单号（收货单号）。</param>
/// <param name="SourceLineNo">来源行号。</param>
public sealed record ReceiveInRequest(
    string LabelCode,
    long MaterialId,
    string UnitCode,
    decimal Quantity,
    long WarehouseId,
    string? BatchNo = null,
    DateOnly? ProductionDate = null,
    DateOnly? ExpiryDate = null,
    long? SupplierId = null,
    byte SourceType = 1,
    string SourceNo = "",
    int? SourceLineNo = null);

/// <summary>收货入库结果。</summary>
/// <param name="LabelId">生成的标签 Id。</param>
/// <param name="BalanceId">受影响的库存余额 Id。</param>
/// <param name="OnHandAfter">入库后的现存量。</param>
/// <param name="InventoryStatus">库存状态（1 可用 2 待检 3 冻结 4 在途）。</param>
public sealed record ReceiveInResult(
    long LabelId,
    long BalanceId,
    decimal OnHandAfter,
    byte InventoryStatus);

/// <summary>
/// 质检放行请求（入库域发起，库存域执行）。
///
/// 一次质检会把同一标签拆成两半：合格的那部分从「待检」移到「可用」，
/// 不合格的那部分直接从待检余额扣掉（实物走拒收单退运）。
/// 两件事必须在同一事务里完成 —— 只做一半会留下"合格了但仍不可用"
/// 或"拒收了但账面还在"的裂缝，那正是这次改造要修的R03。
/// </summary>
/// <param name="LabelCode">标签码，约定为「收货单号-行号」。</param>
/// <param name="QualifiedQuantity">合格数量（可 ≤ 待检余额）。</param>
/// <param name="UnqualifiedQuantity">不合格数量，直接从待检余额扣减。</param>
/// <param name="SourceNo">来源单号（收货单号），写进流水便于追溯。</param>
/// <param name="SourceLineNo">来源行号。</param>
public sealed record InspectStockRequest(
    string LabelCode,
    decimal QualifiedQuantity,
    decimal UnqualifiedQuantity,
    string SourceNo = "",
    int? SourceLineNo = null);

/// <summary>质检放行的库存结果。</summary>
/// <param name="LabelId">标签 Id。</param>
/// <param name="AvailableOnHandAfter">合格部分转入后的可用余额。</param>
/// <param name="InspectionOnHandAfter">扣减后剩余的待检余额（正常应为 0）。</param>
public sealed record InspectStockResult(
    long LabelId,
    decimal AvailableOnHandAfter,
    decimal InspectionOnHandAfter);

/// <summary>
/// 让步接收回补：质检时不合格量已被扣减，特批放行后要把这部分加回可用余额。
/// </summary>
/// <param name="LabelCode">标签码（收货单号-行号）。</param>
/// <param name="Quantity">回补数量（= 拒收单数量）。</param>
/// <param name="SourceNo">来源单号（拒收单号）。</param>
/// <param name="SourceLineNo">来源行号。</param>
public sealed record ConcessionStockRequest(
    string LabelCode,
    decimal Quantity,
    string SourceNo,
    int? SourceLineNo = null);

/// <summary>库存状态迁移请求（冻结/解冻/接收在途）。</summary>
/// <param name="LabelCode">标签码。</param>
/// <param name="Quantity">迁移数量。</param>
/// <param name="SourceNo">来源单号（写流水追溯）。</param>
/// <param name="SourceLineNo">来源行号。</param>
public sealed record StockStatusRequest(
    string LabelCode,
    decimal Quantity,
    string SourceNo,
    int? SourceLineNo = null);

/// <summary>货位/仓库迁移请求（库内移库、在途接收）。</summary>
/// <param name="LabelCode">标签码。</param>
/// <param name="Quantity">迁移数量。</param>
/// <param name="ToLocationId">目标货位。</param>
/// <param name="SourceNo">来源单号。</param>
/// <param name="SourceLineNo">来源行号。</param>
public sealed record StockTransferRequest(
    string LabelCode,
    decimal Quantity,
    long ToLocationId,
    string SourceNo,
    int? SourceLineNo = null);
