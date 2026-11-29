using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData;

/// <summary>
/// 员工可作业库区的读取实现。只查绑定表，不改数据 ——
/// 数据权限的维护仍由「员工」页的 SetZonesAsync 负责。
/// </summary>
internal sealed class EmployeeZoneAccess(MasterDataDbContext db) : IEmployeeZoneAccess
{
    public async Task<IReadOnlyList<long>> GetZoneIdsAsync(
        long employeeId,
        CancellationToken cancellationToken) =>
        await db.EmployeeZones
            .AsNoTracking()
            .Where(x => x.EmployeeId == employeeId)
            .Select(x => x.ZoneId)
            .ToListAsync(cancellationToken);
}
