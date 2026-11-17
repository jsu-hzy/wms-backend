namespace Wms.Contracts.Inventory;

/// <summary>
/// 上架请求：把某一托货从暂存位移到目标货位。
///
/// 为什么用 <see cref="LabelCode"/> 而不是 LabelId？
/// 入库域只知道"收货单号-行号"这个约定，不该知道库存域的自增 Id。
/// </summary>
/// <param name="LabelCode">标签码（收货单号-行号）。</param>
/// <param name="Quantity">上架数量。</param>
/// <param name="ToLocationId">目标货位。</param>
/// <param name="SourceNo">来源单号（收货单号）。</param>
/// <param name="SourceLineNo">来源行号。</param>
public sealed record PutawayStockRequest(
    string LabelCode,
    decimal Quantity,
    long ToLocationId,
    string SourceNo,
    int? SourceLineNo = null);

/// <summary>上架结果。</summary>
/// <param name="LabelId">标签 Id。</param>
/// <param name="FromLocationId">实际移出的货位（由库存域根据标签定位）。</param>
/// <param name="FromBalanceId">移出后的余额 Id。</param>
/// <param name="ToBalanceId">移入后的余额 Id。</param>
/// <param name="OnHandAtTarget">目标货位入库后的现存量。</param>
public sealed record PutawayStockResult(
    long LabelId,
    long FromLocationId,
    long FromBalanceId,
    long ToBalanceId,
    decimal OnHandAtTarget);
