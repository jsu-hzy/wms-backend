using Microsoft.EntityFrameworkCore;
using Wms.Application.Inventory;
using Wms.Contracts.Inventory;

namespace Wms.Infrastructure.Persistence.Inventory;

/// <summary>
/// 库存读模型实现。
///
/// 数量是 <c>Quantity</c> 值对象，投影里不能取 <c>.Value</c>（无法翻译成 SQL），
/// 所以先物化再在内存里转换。盘点页面一次只需要一个仓库的余额，量可控。
/// </summary>
internal sealed class InventoryQueries(InventoryDbContext db) : IInventoryQueries
{
    private readonly InventoryDbContext _db = db;

    public async Task<IReadOnlyList<InventoryBalanceDto>> ListBalancesAsync(
        long? warehouseId,
        long? materialId,
        int take,
        CancellationToken cancellationToken)
    {
        var query = _db.Balances.AsNoTracking();

        if (warehouseId.HasValue)
        {
            query = query.Where(x => x.WarehouseId == warehouseId.Value);
        }

        if (materialId.HasValue)
        {
            query = query.Where(x => x.MaterialId == materialId.Value);
        }

        var balances = await query
            .OrderBy(x => x.WarehouseId)
            .ThenBy(x => x.LocationId)
            .ThenBy(x => x.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

        return balances
            .Select(balance => new InventoryBalanceDto(
                balance.Id,
                balance.LabelId,
                balance.MaterialId,
                balance.WarehouseId,
                balance.ZoneId,
                balance.LocationId,
                balance.BatchNo,
                (byte)balance.Status,
                balance.OnHand.Value,
                balance.Allocated.Value,
                balance.Frozen.Value,
                balance.Available.Value,
                balance.ExpiryDate,
                balance.InboundAt))
            .ToList();
    }
}
