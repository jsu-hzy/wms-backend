using Microsoft.EntityFrameworkCore;
using Wms.Application.Inventory;
using Wms.Contracts.Inventory;

namespace Wms.Infrastructure.Persistence.Inventory;

/// <summary>
/// 对账实现：按「标签 + 货位」分组比对流水累计与余额现存。
///
/// 为什么这里用原生 SQL 而不是 LINQ 的 GroupBy + Sum？
/// 余额的数量列是 <c>Quantity</c>（值对象 + 值转换器），
/// <c>Sum(x =&gt; x.OnHand.Value)</c> 和之前的 OrderBy/投影一样无法翻译成 SQL，
/// 一旦改成"先查出来再在内存里 Sum"，就等于把全表余额拉进内存 —— 这是对账作业，表会很大。
/// 所以这两条聚合直接用原生 SQL，由数据库完成聚合，只回传每组一行。
/// （插值 SQL 会被 EF 参数化，不存在拼接注入。）
///
/// 为什么要两条查询 + 内存比对，而不是一条 FULL OUTER JOIN？
/// 分组聚合能让数据库走索引；内存比对则让"哪边缺了"一目了然 ——
/// 只有流水没余额、只有余额没流水，都是真实存在的异常形态，需要分别能看出来。
/// </summary>
internal sealed class InventoryReconciliation(InventoryDbContext db) : IInventoryReconciliation
{
    private readonly InventoryDbContext _db = db;

    public async Task<ReconciliationReport> ReconcileAsync(CancellationToken cancellationToken)
    {
        // 余额侧：同一 (标签, 货位) 下所有状态的数量合计
        var balances = await _db.Database
            .SqlQuery<BalanceSumRow>($"""
                SELECT b.LabelId, b.LocationId, SUM(b.OnHand) AS OnHand
                FROM dbo.InventoryBalance AS b
                GROUP BY b.LabelId, b.LocationId
                """)
            .ToListAsync(cancellationToken);

        // 流水侧：同一 (标签, 货位) 的增量合计
        var transactions = await _db.Database
            .SqlQuery<TransactionSumRow>($"""
                SELECT t.LabelId, t.LocationId, SUM(t.QuantityDelta) AS Delta
                FROM dbo.InventoryTransaction AS t
                GROUP BY t.LabelId, t.LocationId
                """)
            .ToListAsync(cancellationToken);

        var balanceMap = balances.ToDictionary(x => (x.LabelId, x.LocationId), x => x.OnHand);
        var transactionMap = transactions.ToDictionary(x => (x.LabelId, x.LocationId), x => x.Delta);

        var keys = balanceMap.Keys.Union(transactionMap.Keys).ToList();

        var mismatches = new List<ReconciliationMismatch>();

        foreach (var key in keys)
        {
            var onHand = balanceMap.GetValueOrDefault(key);
            var delta = transactionMap.GetValueOrDefault(key);

            // 完全相等才算对上；差 0.0001 也算错 —— 库存里没有"差不多"
            if (onHand != delta)
            {
                mismatches.Add(new ReconciliationMismatch(
                    key.LabelId,
                    key.LocationId,
                    onHand,
                    delta,
                    onHand - delta));
            }
        }

        return new ReconciliationReport(
            DateTime.Now,
            keys.Count,
            mismatches.Count,
            balanceMap.Values.Sum(),
            transactionMap.Values.Sum(),
            mismatches);
    }

    /// <summary>余额聚合行。EF 按列名映射，因此属性名必须与 SQL 别名一致。</summary>
    private sealed class BalanceSumRow
    {
        public long LabelId { get; set; }

        public long LocationId { get; set; }

        public decimal OnHand { get; set; }
    }

    /// <summary>流水聚合行。</summary>
    private sealed class TransactionSumRow
    {
        public long LabelId { get; set; }

        public long LocationId { get; set; }

        public decimal Delta { get; set; }
    }
}
