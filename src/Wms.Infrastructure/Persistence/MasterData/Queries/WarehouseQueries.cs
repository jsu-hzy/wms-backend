using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Queries;

/// <summary>
/// 仓库 / 库区 / 货位查询的 EF 实现。
///
/// 货位查询特意按 <c>PickSequence</c> 排序：
/// PDA 上"下一个去哪"就是按这个顺序走的，让数据库排好比前端排更省事，
/// 而且能直接吃到 IX_Location_Zone 索引的顺序。
/// </summary>
internal sealed class WarehouseQueries(MasterDataDbContext db) : IWarehouseQueries
{
    private readonly MasterDataDbContext _db = db;

    public async Task<IReadOnlyList<WarehouseDto>> ListAsync(bool? isActive, CancellationToken cancellationToken)
    {
        var query = _db.Warehouses.AsNoTracking();

        if (isActive.HasValue)
        {
            query = query.Where(x => x.IsActive == isActive.Value);
        }

        return await query
            .OrderBy(x => x.WarehouseCode)
            .Select(x => new WarehouseDto(x.Id, x.WarehouseCode, x.WarehouseName, x.IsVirtual, x.IsActive))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ZoneDto>> ListZonesAsync(long? warehouseId, CancellationToken cancellationToken)
    {
        var query = _db.Zones.AsNoTracking();

        if (warehouseId.HasValue)
        {
            query = query.Where(x => x.WarehouseId == warehouseId.Value);
        }

        return await query
            .OrderBy(x => x.ZoneCode)
            // 枚举转成 byte 输出：Contracts 不依赖 Domain，前端按数字处理更稳定
            .Select(x => new ZoneDto(
                x.Id,
                x.ZoneCode,
                x.ZoneName,
                x.WarehouseId,
                (byte)x.ZoneType,
                x.IsActive))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LocationDto>> ListLocationsAsync(long? zoneId, CancellationToken cancellationToken)
    {
        var query = _db.Locations.AsNoTracking();

        if (zoneId.HasValue)
        {
            query = query.Where(x => x.ZoneId == zoneId.Value);
        }

        // MaxCapacity 是值对象，投影里取 .Value 无法翻译成 SQL，
        // 所以先物化实体再转 DTO（货位数量级不大，可接受）。
        var entities = await query
            .OrderBy(x => x.ZoneId)
            .ThenBy(x => x.PickSequence)
            .ThenBy(x => x.LocationCode)
            .ToListAsync(cancellationToken);

        return entities
            .Select(x => new LocationDto(
                x.Id,
                x.LocationCode,
                x.ZoneId,
                x.MaxCapacity.Value,
                x.IsMixAllowed,
                x.PickSequence,
                x.IsActive))
            .ToList();
    }
}
