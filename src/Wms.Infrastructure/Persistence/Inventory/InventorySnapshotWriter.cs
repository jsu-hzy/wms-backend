using Microsoft.EntityFrameworkCore;
using Wms.Application.Inventory;
using Wms.Domain.Inventory;
using Wms.Infrastructure.Persistence.MasterData;

namespace Wms.Infrastructure.Persistence.Inventory;

/// <summary>
/// 库存快照写入实现。
///
/// 只负责"把缺失的行补进当前 DbContext"，不在这里 SaveChanges：
/// 盘点开始时计划状态和快照要一起提交；每日维护也要把快照和审计一起提交。
/// 由调用方掌握提交边界，才能保证"要么都成功、要么都回滚"。
/// </summary>
internal sealed class InventorySnapshotWriter(
    InventoryDbContext db,
    MasterDataDbContext masterData) : IInventorySnapshotWriter
{
    public async Task<int> WriteAsync(
        DateOnly date,
        long? warehouseId,
        IReadOnlyCollection<long>? zoneIds,
        CancellationToken cancellationToken)
    {
        var query = db.Balances.AsNoTracking();

        if (warehouseId.HasValue)
        {
            query = query.Where(x => x.WarehouseId == warehouseId.Value);
        }
        else
        {
            // 每日整仓快照必须排除在途虚拟仓，否则总库存会把在途算两遍。
            var virtualIds = await masterData.Warehouses
                .AsNoTracking()
                .Where(x => x.IsVirtual)
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

            if (virtualIds.Count > 0)
            {
                query = query.Where(x => !virtualIds.Contains(x.WarehouseId));
            }
        }

        if (zoneIds is not null)
        {
            query = query.Where(x => zoneIds.Contains(x.ZoneId));
        }

        // Quantity 是值对象，Sum(x => x.OnHand.Value) 无法翻译成 SQL；
        // 先取回余额行再在内存里聚合，快照是低频操作，这个代价可以接受。
        var balances = await query.ToListAsync(cancellationToken);

        var rows = balances
            .GroupBy(x => new { x.MaterialId, x.WarehouseId })
            .Select(group => new
            {
                group.Key.MaterialId,
                group.Key.WarehouseId,
                OnHand = group.Sum(x => x.OnHand.Value),
                Allocated = group.Sum(x => x.Allocated.Value),
                Frozen = group.Sum(x => x.Frozen.Value)
            })
            .ToList();

        if (rows.Count == 0)
        {
            return 0;
        }

        var existingKeys = await db.InventorySnapshots
            .AsNoTracking()
            .Where(x => x.SnapshotDate == date)
            .Select(x => new { x.WarehouseId, x.MaterialId })
            .ToListAsync(cancellationToken);

        var existing = existingKeys
            .Select(x => (x.WarehouseId, x.MaterialId))
            .ToHashSet();

        var now = DateTime.Now;
        var inserted = 0;

        foreach (var row in rows)
        {
            if (existing.Contains((row.WarehouseId, row.MaterialId)))
            {
                continue;
            }

            db.InventorySnapshots.Add(InventorySnapshot.Create(
                date,
                row.MaterialId,
                row.WarehouseId,
                row.OnHand,
                row.Allocated,
                row.Frozen,
                now));

            inserted++;
        }

        return inserted;
    }
}
