using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;
using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Commands;

/// <summary>
/// 单位写用例实现。
///
/// 单位被物料外键引用，所以"停用"必须允许、但"删除"不能提供 ——
/// 有物料引用的单位一旦物理删除，物料就指向了不存在的行。
/// </summary>
internal sealed class UnitCommands(
    MasterDataDbContext db,
    IValidator<CreateUnitRequest> createValidator,
    IValidator<UpdateUnitRequest> updateValidator) : IUnitCommands
{
    private readonly MasterDataDbContext _db = db;
    private readonly IValidator<CreateUnitRequest> _createValidator = createValidator;
    private readonly IValidator<UpdateUnitRequest> _updateValidator = updateValidator;

    public async Task CreateAsync(CreateUnitRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(_createValidator, request, cancellationToken);

        var code = request.UnitCode.Trim();

        if (await _db.Units.AnyAsync(x => x.UnitCode == code, cancellationToken))
        {
            throw new DomainException($"单位编码 {code} 已存在。");
        }

        _db.Units.Add(Unit.Create(code, request.UnitName, request.DecimalPlaces));

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(string unitCode, UpdateUnitRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(_updateValidator, request, cancellationToken);

        var unit = await FindAsync(unitCode, cancellationToken);
        unit.Update(request.UnitName, request.DecimalPlaces);

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetActiveAsync(string unitCode, bool isActive, CancellationToken cancellationToken)
    {
        var unit = await FindAsync(unitCode, cancellationToken);

        if (isActive)
        {
            unit.Activate();
        }
        else
        {
            unit.Deactivate();
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Unit> FindAsync(string unitCode, CancellationToken cancellationToken) =>
        await _db.Units.FirstOrDefaultAsync(x => x.UnitCode == unitCode, cancellationToken)
        ?? throw new DomainException($"单位 {unitCode} 不存在。");
}

/// <summary>
/// 往来单位写用例实现。
///
/// 接口层收到的是 byte（1/2/3），这里才强转成枚举：
/// 强转之前必须先确认值合法，否则 (PartnerType)0 会一路穿透到数据库，
/// 变成一条"既不是供应商也不是客户"的记录，报表按类型分组时直接消失。
/// </summary>
internal sealed class PartnerCommands(
    MasterDataDbContext db,
    IValidator<CreatePartnerRequest> createValidator,
    IValidator<UpdatePartnerRequest> updateValidator) : IPartnerCommands
{
    private readonly MasterDataDbContext _db = db;
    private readonly IValidator<CreatePartnerRequest> _createValidator = createValidator;
    private readonly IValidator<UpdatePartnerRequest> _updateValidator = updateValidator;

    public async Task<long> CreateAsync(CreatePartnerRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(_createValidator, request, cancellationToken);

        var code = request.PartnerCode.Trim();

        if (await _db.Partners.AnyAsync(x => x.PartnerCode == code, cancellationToken))
        {
            throw new DomainException($"往来单位编码 {code} 已存在。");
        }

        var partner = Partner.Create(
            code,
            request.PartnerName,
            (PartnerType)request.PartnerType,
            request.ContactPerson,
            request.ContactPhone,
            request.Address);

        _db.Partners.Add(partner);
        await _db.SaveChangesAsync(cancellationToken);

        return partner.Id;
    }

    public async Task UpdateAsync(long id, UpdatePartnerRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(_updateValidator, request, cancellationToken);

        var partner = await _db.Partners.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"往来单位 {id} 不存在。");

        partner.Update(
            request.PartnerName,
            (PartnerType)request.PartnerType,
            request.ContactPerson,
            request.ContactPhone,
            request.Address);

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetActiveAsync(long id, bool isActive, CancellationToken cancellationToken)
    {
        var partner = await _db.Partners.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            ?? throw new DomainException($"往来单位 {id} 不存在。");

        if (isActive)
        {
            partner.Activate();
        }
        else
        {
            partner.Deactivate();
        }

        await _db.SaveChangesAsync(cancellationToken);
    }
}
