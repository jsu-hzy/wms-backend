using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Queries;

/// <summary>
/// 物料查询的 EF 实现。
///
/// <c>Select</c> 里直接 new DTO 而不是先查出实体再手动映射：
/// EF 会把这段投影翻译成只 SELECT 需要的列（见生成的 SQL），
/// 不会把 Specification、Remark、RowVersion 这些列带出来。
/// 这也是不用 AutoMapper 的原因之一 —— 手写投影能精确控制列的取舍，
/// AutoMapper 的 ProjectTo 出错时是运行期报错，且不好定位。
/// </summary>
internal sealed class MaterialQueries(MasterDataDbContext db) : IMaterialQueries
{
    private readonly MasterDataDbContext _db = db;

    public async Task<IReadOnlyList<MaterialListItem>> ListAsync(
        string? keyword,
        bool? isActive,
        int take,
        CancellationToken cancellationToken)
    {
        var query = _db.Materials.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            // 用 EF.Functions.Like 而不是 Contains：
            // Contains 在某些版本会翻译成 CHARINDEX，语义相同但执行计划更差；
            // Like 能走出 IX_Material_Name 的索引范围扫描。
            var pattern = $"%{keyword.Trim()}%";
            query = query.Where(x => EF.Functions.Like(x.MaterialCode, pattern)
                                  || EF.Functions.Like(x.MaterialName, pattern));
        }

        if (isActive.HasValue)
        {
            query = query.Where(x => x.IsActive == isActive.Value);
        }

        return await query
            .OrderBy(x => x.MaterialCode)
            .Take(take)
            .Select(x => new MaterialListItem(
                x.Id,
                x.MaterialCode,
                x.MaterialName,
                x.BaseUnitCode,
                x.IsBatchManaged,
                x.IsShelfLifeManaged,
                x.IsInspectionExempt,
                x.IsActive))
            .ToListAsync(cancellationToken);
    }

    public async Task<MaterialDetail?> GetAsync(long id, CancellationToken cancellationToken)
    {
        // 这里先把实体查出来、再在内存里转 DTO，而不是在 Select 里直接 new。
        // 原因是 SafetyStock 是值对象，写 x.SafetyStock.Value 这种"属性里再取属性"
        // EF 无法翻译成 SQL，会在运行期抛"无法翻译表达式"。
        // 详情只查一条，多带的几列可以接受 —— 正确性优先于省几列 IO。
        var entity = await _db.Materials
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (entity is null)
        {
            return null;
        }

        return new MaterialDetail(
            entity.Id,
            entity.MaterialCode,
            entity.MaterialName,
            entity.Specification,
            entity.CategoryCode,
            entity.BaseUnitCode,
            entity.IsBatchManaged,
            entity.IsShelfLifeManaged,
            entity.IsInspectionExempt,
            entity.SafetyStock.Value,
            entity.IsActive,
            entity.Remark);
    }
}
