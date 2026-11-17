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
