using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Queries;

/// <summary>
/// 往来单位查询的 EF 实现。
///
/// 注意 <c>PartnerType == 3(Both)</c> 的过滤语义：
/// 查"供应商"时要同时匹配 1 和 3，否则既供货又收货的单位在收货单上选不到。
/// 这个易漏点放在查询实现里统一处理，避免每个调用方各写一遍再各漏一次。
/// </summary>
internal sealed class PartnerQueries(MasterDataDbContext db) : IPartnerQueries
{
    private readonly MasterDataDbContext _db = db;

    public async Task<IReadOnlyList<PartnerDto>> ListAsync(
        byte? partnerType,
        bool? isActive,
        CancellationToken cancellationToken)
    {
        var query = _db.Partners.AsNoTracking();

        if (partnerType.HasValue)
        {
            var type = partnerType.Value;

            // 查 1(供应商) 或 2(客户) 时都要带上 3(两者都是)
            query = type is 1 or 2
                ? query.Where(x => (byte)x.PartnerType == type || (byte)x.PartnerType == 3)
                : query.Where(x => (byte)x.PartnerType == type);
        }

        if (isActive.HasValue)
        {
            query = query.Where(x => x.IsActive == isActive.Value);
        }

        return await query
            .OrderBy(x => x.PartnerCode)
            .Select(x => new PartnerDto(
                x.Id,
                x.PartnerCode,
                x.PartnerName,
                (byte)x.PartnerType,
                x.ContactPerson,
                x.ContactPhone,
                x.IsActive))
            .ToListAsync(cancellationToken);
    }
}
