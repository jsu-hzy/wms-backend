namespace Wms.Application.Inventory;

/// <summary>
/// 盘点专用的库存写入口 —— 三个 Write 里的第三个。
///
/// 为什么盘点必须独立一个接口，而不是复用入库/出库那两个？
/// 因为盘点的语义完全不同：它不是"因为业务动作而变动"，而是"账实不符，以实盘为准"。
/// 混进入库/出库接口，会出现"拣货时顺手改一下库存"这种说不清来源的变动；
/// 独立之后，流水类型能精确区分"收发"与"盘盈盘亏"，
/// 查账时一眼能看出哪些数字是人为修正的。
///
/// 参数用 <see cref="IReadOnlyList{T}"/> 一次性提交整张盘点单：
/// 盘点必须整单过账，不能盘一条过一条 —— 中途失败会留下一半调平、一半没调的账。
/// </summary>
public interface IStocktakeStockWriter
{
    /// <summary>盘点过账：按实盘数调整余额，并写盘盈/盘亏流水。</summary>
    Task<StocktakePostResult> PostAsync(StocktakePostRequest request, CancellationToken cancellationToken);
}

/// <summary>盘点过账请求。</summary>
/// <param name="SourceNo">盘点单号。</param>
/// <param name="Lines">盘点明细。</param>
public sealed record StocktakePostRequest(
    string SourceNo,
    IReadOnlyList<StocktakePostLine> Lines);

/// <summary>
/// 盘点明细：某条余额的实盘数量。
///
/// 为什么要传快照（<see cref="BookQuantity"/> + <see cref="SnapshotAt"/>）？
/// 过账基准是「实盘 − 快照 − 到录入时点为止的变动」，只给实盘数就只能拿当前现存去减，
/// 盘点之后真实发生的出入库会被当成差异抹平。
/// 这些值来自盘点行本身，不是前端传的 —— 调用方改不了"差多少"。
/// </summary>
/// <param name="BalanceId">余额行。</param>
/// <param name="CountedQuantity">实盘数量。</param>
/// <param name="BookQuantity">建计划时的账面快照。</param>
/// <param name="SnapshotAt">快照时点。</param>
/// <param name="CountedAt">录入实盘数的时点；为空时按当前时间。</param>
/// <param name="Remark">备注。</param>
public sealed record StocktakePostLine(
    long BalanceId,
    decimal CountedQuantity,
    decimal BookQuantity = 0m,
    DateTime? SnapshotAt = null,
    DateTime? CountedAt = null,
    string? Remark = null);

/// <summary>盘点过账结果。</summary>
/// <param name="SourceNo">盘点单号。</param>
/// <param name="AdjustedLines">产生差异的条数。</param>
/// <param name="GainQuantity">盘盈合计。</param>
/// <param name="LossQuantity">盘亏合计。</param>
public sealed record StocktakePostResult(
    string SourceNo,
    int AdjustedLines,
    decimal GainQuantity,
    decimal LossQuantity);
