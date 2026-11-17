using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Queries;

/// <summary>
/// 单位换算查询实现。
///
/// 投影里取 <c>x.Material!.MaterialCode</c> 会翻译成一次 INNER JOIN ——
/// 比前端拿到 MaterialId 再逐条查物料省 N 次往返。
/// </summary>
internal sealed class UnitConversionQueries(MasterDataDbContext db) : IUnitConversionQueries
{
    private readonly MasterDataDbContext _db = db;

    public async Task<IReadOnlyList<UnitConversionDto>> ListAsync(
        long? materialId,
        CancellationToken cancellationToken)
    {
        var query = _db.UnitConversions.AsNoTracking();

        if (materialId.HasValue)
        {
            query = query.Where(x => x.MaterialId == materialId.Value);
        }

        return await query
            .OrderBy(x => x.MaterialId)
            .ThenBy(x => x.FromUnitCode)
            .ThenBy(x => x.ToUnitCode)
            .Select(x => new UnitConversionDto(
                x.Id,
                x.MaterialId,
                x.Material!.MaterialCode,
                x.FromUnitCode,
                x.ToUnitCode,
                x.Factor))
            .ToListAsync(cancellationToken);
    }
}
