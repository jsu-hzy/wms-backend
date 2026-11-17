using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;
using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Commands;

/// <summary>
/// 单位换算写用例实现。
///
/// 唯一性 (MaterialId, FromUnitCode, ToUnitCode) 先查一次给友好提示，
/// 真正的保证仍是数据库的 UQ_UnitConversion —— 并发下两个请求可能都查到"不重复"。
/// 不要试图用"查一下再插"来保证唯一，那只是把概率降低。
/// </summary>
internal sealed class UnitConversionCommands(
    MasterDataDbContext db,
    IValidator<CreateUnitConversionRequest> createValidator,
    IValidator<UpdateUnitConversionRequest> updateValidator) : IUnitConversionCommands
{
    private readonly MasterDataDbContext _db = db;

    public async Task<long> CreateAsync(CreateUnitConversionRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(createValidator, request, cancellationToken);

        var material = await _db.Materials
            .FirstOrDefaultAsync(x => x.Id == request.MaterialId, cancellationToken)
            ?? throw new DomainException($"物料 {request.MaterialId} 不存在。");

        var from = request.FromUnitCode.Trim();
        var to = request.ToUnitCode.Trim();

        // 两个单位都必须是已维护的单位，否则换算出来的是"虚构单位"的量
        var knownUnits = await _db.Units
            .Where(x => x.UnitCode == from || x.UnitCode == to)
            .Select(x => x.UnitCode)
            .ToListAsync(cancellationToken);

        if (!knownUnits.Contains(from, StringComparer.OrdinalIgnoreCase))
        {
            throw new DomainException($"源单位 {from} 未在单位主数据中维护。");
        }

        if (!knownUnits.Contains(to, StringComparer.OrdinalIgnoreCase))
        {
            throw new DomainException($"目标单位 {to} 未在单位主数据中维护。");
        }

        var exists = await _db.UnitConversions.AnyAsync(
            x => x.MaterialId == material.Id && x.FromUnitCode == from && x.ToUnitCode == to,
            cancellationToken);

        if (exists)
        {
            throw new DomainException(
                $"物料 {material.MaterialCode} 已有 {from} → {to} 的换算规则，请直接修改换算率。");
        }

        var conversion = UnitConversion.Create(material.Id, from, to, request.Factor);
        _db.UnitConversions.Add(conversion);

        await _db.SaveChangesAsync(cancellationToken);
        return conversion.Id;
    }

    public async Task UpdateAsync(long id, UpdateUnitConversionRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(updateValidator, request, cancellationToken);

        var conversion = await _db.UnitConversions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"换算规则 {id} 不存在。");

        conversion.UpdateFactor(request.Factor);
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken)
    {
        var conversion = await _db.UnitConversions.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"换算规则 {id} 不存在。");

        // 主数据一般不物理删除，这里是例外：换算规则没有状态列，
        // 而错误的换算率会污染之后所有换算，必须能彻底移除。
        _db.UnitConversions.Remove(conversion);
        await _db.SaveChangesAsync(cancellationToken);
    }
}
