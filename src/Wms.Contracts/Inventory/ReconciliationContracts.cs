namespace Wms.Contracts.Inventory;

/// <summary>
/// 对账报告。
///
/// 对账的口径：按「标签 + 货位」把流水增量求和，与同一组合下的余额现存量比对。
/// 为什么按"标签+货位"而不是按余额行？
/// 因为流水表里没有库存状态（可用/待检/冻结），一个标签在一个货位上
/// 可能同时有可用与待检两条余额，流水无法区分它们，只能合起来比。
/// 这不是缺陷：对账要回答的是"货数对不对"，而不是"状态分得对不对"。
/// </summary>
/// <param name="CheckedAt">对账时间。</param>
/// <param name="ComparedGroups">参与比对的组合数。</param>
/// <param name="MismatchCount">不一致的组合数。</param>
/// <param name="TotalOnHand">余额现存量合计。</param>
/// <param name="TotalTransactionDelta">流水增量合计。</param>
/// <param name="Mismatches">不一致明细。</param>
public sealed record ReconciliationReport(
    DateTime CheckedAt,
    int ComparedGroups,
    int MismatchCount,
    decimal TotalOnHand,
    decimal TotalTransactionDelta,
    IReadOnlyList<ReconciliationMismatch> Mismatches);

/// <summary>一条不一致明细。</summary>
/// <param name="LabelId">标签。</param>
/// <param name="LocationId">货位。</param>
/// <param name="OnHand">余额现存量。</param>
/// <param name="TransactionDelta">流水累计增量。</param>
/// <param name="Difference">差额（余额 - 流水）。</param>
public sealed record ReconciliationMismatch(
    long LabelId,
    long LocationId,
    decimal OnHand,
    decimal TransactionDelta,
    decimal Difference);
