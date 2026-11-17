using Microsoft.EntityFrameworkCore;
using Wms.Application.Reports;
using Wms.Contracts.Reports;
using Wms.Infrastructure.Persistence.Inventory;

namespace Wms.Infrastructure.Persistence.Reports;

/// <summary>
/// 报表查询实现：全部走 <c>vw_</c> 视图。
///
/// 为什么注入 InventoryDbContext？
/// 只是借它的连接与 SqlQuery 能力，SQL 里**没有任何业务表**（只 FROM 视图）。
/// 把报表集中在一个文件里，评审时一眼就能看出有没有人偷偷 join 业务表。
///
/// 为什么中间多一层 Row 类而不是直接 SqlQuery&lt;Dto&gt;？
/// <c>SqlQuery&lt;T&gt;</c> 要求 T 有无参构造 + 可写属性；
/// Contracts 里的 DTO 是 record（只有位置参数构造），直接映射会在运行期抛
/// "cannot be constructed"。用内部 Row 承接下来再转 DTO，类型安全且契约不受污染。
/// </summary>
internal sealed class ReportQueries(InventoryDbContext db) : IReportQueries
{
    private readonly InventoryDbContext _db = db;

    public async Task<IReadOnlyList<InventoryOnHandRow>> InventoryOnHandAsync(CancellationToken cancellationToken)
    {
        var rows = await _db.Database
            .SqlQuery<OnHandRow>($"""
                SELECT MaterialId, WarehouseId, Status, OnHand, Allocated, Frozen,
                       Available, LocationCount, LabelCount
                FROM dbo.vw_InventoryOnHand
                ORDER BY MaterialId, WarehouseId, Status
                """)
            .ToListAsync(cancellationToken);

        return rows
            .Select(x => new InventoryOnHandRow(
                x.MaterialId, x.WarehouseId, x.Status, x.OnHand, x.Allocated,
                x.Frozen, x.Available, x.LocationCount, x.LabelCount))
            .ToList();
    }

    public async Task<IReadOnlyList<InventoryDailyRow>> TransactionDailyAsync(
        int days,
        CancellationToken cancellationToken)
    {
        // 用天数反推起始日期，而不是让调用方传日期：
        // 传日期就会有人传未来日期、传反区间，报表还得各写一遍校验
        var from = DateTime.Today.AddDays(-Math.Clamp(days, 1, 365));

        var rows = await _db.Database
            .SqlQuery<DailyRow>($"""
                SELECT OccurDate, MaterialId, WarehouseId, MoveType, QuantityDelta, TransactionCount
                FROM dbo.vw_InventoryTransactionDaily
                WHERE OccurDate >= {from}
                ORDER BY OccurDate DESC, MaterialId, MoveType
                """)
            .ToListAsync(cancellationToken);

        return rows
            .Select(x => new InventoryDailyRow(
                x.OccurDate, x.MaterialId, x.WarehouseId, x.MoveType, x.QuantityDelta, x.TransactionCount))
            .ToList();
    }

    public async Task<IReadOnlyList<PickProgressRow>> PickProgressAsync(CancellationToken cancellationToken)
    {
        var rows = await _db.Database
            .SqlQuery<ProgressRow>($"""
                SELECT ZoneId, Status, TaskCount, RequiredQuantity, PickedQuantity, CompletionRate
                FROM dbo.vw_PickTaskProgress
                ORDER BY ZoneId, Status
                """)
            .ToListAsync(cancellationToken);

        return rows
            .Select(x => new PickProgressRow(
                x.ZoneId, x.Status, x.TaskCount, x.RequiredQuantity, x.PickedQuantity, x.CompletionRate))
            .ToList();
    }

    private sealed class OnHandRow
    {
        public long MaterialId { get; set; }

        public long WarehouseId { get; set; }

        public byte Status { get; set; }

        public decimal OnHand { get; set; }

        public decimal Allocated { get; set; }

        public decimal Frozen { get; set; }

        public decimal Available { get; set; }

        public int LocationCount { get; set; }

        public int LabelCount { get; set; }
    }

    private sealed class DailyRow
    {
        public DateTime OccurDate { get; set; }

        public long MaterialId { get; set; }

        public long WarehouseId { get; set; }

        public byte MoveType { get; set; }

        public decimal QuantityDelta { get; set; }

        public int TransactionCount { get; set; }
    }

    private sealed class ProgressRow
    {
        public long ZoneId { get; set; }

        public byte Status { get; set; }

        public int TaskCount { get; set; }

        public decimal RequiredQuantity { get; set; }

        public decimal PickedQuantity { get; set; }

        public decimal CompletionRate { get; set; }
    }
}
