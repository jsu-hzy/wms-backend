using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;
using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Commands;

/// <summary>
/// 仓库 / 库区 / 货位写用例实现。
///
/// 这一层只做三件事：查父级是否可用、调领域方法、保存。
/// 值得注意的两条"级联保护"：
/// 1. 仓库下还有启用的库区时，不许停用仓库；
/// 2. 库区下还有启用的货位时，不许停用库区。
/// 理由：停用父级却让子级还在跑，等于埋了一个"数据看着在、业务用不了"的坑 ——
/// 报表按仓库汇总会突然少一整块，而没人知道为什么。
/// </summary>
internal sealed class OrganizationCommands(
    MasterDataDbContext db,
    IValidator<CreateWarehouseRequest> createWarehouseValidator,
    IValidator<UpdateWarehouseRequest> updateWarehouseValidator,
    IValidator<CreateZoneRequest> createZoneValidator,
    IValidator<UpdateZoneRequest> updateZoneValidator,
    IValidator<CreateLocationRequest> createLocationValidator,
    IValidator<UpdateLocationRequest> updateLocationValidator) : IOrganizationCommands
{
    private readonly MasterDataDbContext _db = db;

    // ── 仓库 ────────────────────────────────────────────────

    public async Task<long> CreateWarehouseAsync(CreateWarehouseRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(createWarehouseValidator, request, cancellationToken);

        var code = request.WarehouseCode.Trim();

        if (await _db.Warehouses.AnyAsync(x => x.WarehouseCode == code, cancellationToken))
        {
            throw new DomainException($"仓库编码 {code} 已存在。");
        }

        var warehouse = Warehouse.Create(code, request.WarehouseName, request.IsVirtual);
        _db.Warehouses.Add(warehouse);

        await _db.SaveChangesAsync(cancellationToken);
        return warehouse.Id;
    }

    public async Task UpdateWarehouseAsync(long id, UpdateWarehouseRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(updateWarehouseValidator, request, cancellationToken);

        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"仓库 {id} 不存在。");

        warehouse.Update(request.WarehouseName);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetWarehouseActiveAsync(long id, bool isActive, CancellationToken cancellationToken)
    {
        var warehouse = await _db.Warehouses.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"仓库 {id} 不存在。");

        if (!isActive)
        {
            var activeZones = await _db.Zones.CountAsync(
                x => x.WarehouseId == id && x.IsActive,
                cancellationToken);

            if (activeZones > 0)
            {
                throw new DomainException(
                    $"仓库 {warehouse.WarehouseCode} 下还有 {activeZones} 个启用的库区，请先停用它们。");
            }

            warehouse.Deactivate();
        }
        else
        {
            warehouse.Activate();
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    // ── 库区 ────────────────────────────────────────────────

    public async Task<long> CreateZoneAsync(CreateZoneRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(createZoneValidator, request, cancellationToken);

        var code = request.ZoneCode.Trim();

        if (await _db.Zones.AnyAsync(x => x.ZoneCode == code, cancellationToken))
        {
            throw new DomainException($"库区编码 {code} 已存在。");
        }

        // 父级必须存在且启用：往一个已停用的仓库里加库区，等于建了一个没人能用的位置
        var warehouse = await _db.Warehouses
            .FirstOrDefaultAsync(x => x.Id == request.WarehouseId, cancellationToken)
            ?? throw new DomainException($"仓库 {request.WarehouseId} 不存在。");

        if (!warehouse.IsActive)
        {
            throw new DomainException($"仓库 {warehouse.WarehouseCode} 已停用，不能在其下新建库区。");
        }

        var zone = Zone.Create(code, request.ZoneName, request.WarehouseId, (ZoneType)request.ZoneType);
        _db.Zones.Add(zone);

        await _db.SaveChangesAsync(cancellationToken);
        return zone.Id;
    }

    public async Task UpdateZoneAsync(long id, UpdateZoneRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(updateZoneValidator, request, cancellationToken);

        var zone = await _db.Zones.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"库区 {id} 不存在。");

        zone.Update(request.ZoneName, (ZoneType)request.ZoneType);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetZoneActiveAsync(long id, bool isActive, CancellationToken cancellationToken)
    {
        var zone = await _db.Zones.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"库区 {id} 不存在。");

        if (!isActive)
        {
            var activeLocations = await _db.Locations.CountAsync(
                x => x.ZoneId == id && x.IsActive,
                cancellationToken);

            if (activeLocations > 0)
            {
                throw new DomainException(
                    $"库区 {zone.ZoneCode} 下还有 {activeLocations} 个启用的货位，请先停用它们。");
            }

            zone.Deactivate();
        }
        else
        {
            zone.Activate();
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    // ── 货位 ────────────────────────────────────────────────

    public async Task<long> CreateLocationAsync(CreateLocationRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(createLocationValidator, request, cancellationToken);

        var code = request.LocationCode.Trim();

        if (await _db.Locations.AnyAsync(x => x.LocationCode == code, cancellationToken))
        {
            throw new DomainException($"货位编码 {code} 已存在。");
        }

        var zone = await _db.Zones.FirstOrDefaultAsync(x => x.Id == request.ZoneId, cancellationToken)
            ?? throw new DomainException($"库区 {request.ZoneId} 不存在。");

        if (!zone.IsActive)
        {
            throw new DomainException($"库区 {zone.ZoneCode} 已停用，不能在其下新建货位。");
        }

        var location = Location.Create(
            code,
            request.ZoneId,
            Quantity.Of(request.MaxCapacity),
            request.IsMixAllowed,
            request.PickSequence,
            request.AisleCode,
            request.RackNo,
            request.LevelNo,
            request.PositionNo);

        _db.Locations.Add(location);

        await _db.SaveChangesAsync(cancellationToken);
        return location.Id;
    }

    public async Task UpdateLocationAsync(long id, UpdateLocationRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(updateLocationValidator, request, cancellationToken);

        var location = await _db.Locations.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"货位 {id} 不存在。");

        location.Update(
            Quantity.Of(request.MaxCapacity),
            request.IsMixAllowed,
            request.PickSequence);

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetLocationActiveAsync(long id, bool isActive, CancellationToken cancellationToken)
    {
        var location = await _db.Locations.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"货位 {id} 不存在。");

        if (isActive)
        {
            location.Activate();
        }
        else
        {
            location.Deactivate();
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
