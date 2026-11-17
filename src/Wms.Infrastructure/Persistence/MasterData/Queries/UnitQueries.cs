using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Queries;

/// <summary>
/// 单位查询的 EF 实现。
///
/// 关键点：<c>AsNoTracking()</c>。
/// 只读查询不需要变更追踪，关掉它能省掉每个对象的状态快照和后续的变更比对。
/// 列表页动辄几百条时，这不是微优化。
/// </summary>
internal sealed class UnitQueries(MasterDataDbContext db) : IUnitQueries
{
    private readonly MasterDataDbContext _db = db;

    public async Task<IReadOnlyList<UnitDto>> ListAsync(bool? isActive, CancellationToken cancellationToken)
    {
        var query = _db.Units.AsNoTracking();

        if (isActive.HasValue)
        {
            query = query.Where(x => x.IsActive == isActive.Value);
        }

        return await query
            .OrderBy(x => x.UnitCode)
            .Select(x => new UnitDto(x.UnitCode, x.UnitName, x.DecimalPlaces, x.IsActive))
            .ToListAsync(cancellationToken);
    }
}
