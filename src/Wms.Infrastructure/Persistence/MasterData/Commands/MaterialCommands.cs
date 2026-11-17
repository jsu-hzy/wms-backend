using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Wms.Application.MasterData;
using Wms.Contracts.MasterData;
using Wms.Domain.Common;
using Wms.Domain.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Commands;

/// <summary>
/// 物料写用例的 EF 实现。
///
/// 职责边界：这里只做"取数据、调领域方法、保存"，
/// 业务规则一行都不写 —— 校验在 validator，规则在实体方法里。
/// 检验标准：把本类删掉换成一个 Dapper 实现，业务规则应该原样还在。
///
/// 关于编码重复：先查一次再插入只是"友好提示"，
/// 真正的唯一性由数据库 UQ_Material_Code 保证。
/// 并发下两个请求可能都查到"不重复"，此时会抛 DbUpdateException ——
/// 这才是正确的兜底，不要试图用"查一下再插"来保证唯一。
/// </summary>
internal sealed class MaterialCommands(
    MasterDataDbContext db,
    IValidator<CreateMaterialRequest> createValidator,
    IValidator<UpdateMaterialRequest> updateValidator) : IMaterialCommands
{
    private readonly MasterDataDbContext _db = db;
    private readonly IValidator<CreateMaterialRequest> _createValidator = createValidator;
    private readonly IValidator<UpdateMaterialRequest> _updateValidator = updateValidator;

    public async Task<long> CreateAsync(CreateMaterialRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(_createValidator, request, cancellationToken);

        var code = request.MaterialCode.Trim();

        // 提前查一次，把"编码重复"变成可读的 422 而不是数据库唯一键冲突的 500
        var exists = await _db.Materials.AnyAsync(x => x.MaterialCode == code, cancellationToken);
        if (exists)
        {
            throw new DomainException($"物料编码 {code} 已存在，不能重复创建。");
        }

        // 单位不存在时，数据库会给外键错误，但错误信息对用户毫无意义。
        // 这里先查一次，把"选错单位"变成一句人能看懂的话。
        var unitExists = await _db.Units.AnyAsync(x => x.UnitCode == request.BaseUnitCode, cancellationToken);
        if (!unitExists)
        {
            throw new DomainException($"基本单位 {request.BaseUnitCode} 不存在，请先在单位主数据里维护。");
        }

        var material = Material.Create(
            code,
            request.MaterialName,
            request.BaseUnitCode,
            request.IsBatchManaged,
            request.IsShelfLifeManaged,
            request.IsInspectionExempt,
            Quantity.Of(request.SafetyStock),
            request.Specification,
            request.CategoryCode,
            request.Remark);

        _db.Materials.Add(material);

        // 审计字段由 AuditSaveChangesInterceptor 在 SaveChanges 时统一填，这里不用管
        await _db.SaveChangesAsync(cancellationToken);

        return material.Id;
    }

    public async Task UpdateAsync(long id, UpdateMaterialRequest request, CancellationToken cancellationToken)
    {
        await CommandValidation.EnsureValidAsync(_updateValidator, request, cancellationToken);

        var material = await FindAsync(id, cancellationToken);

        material.Update(
            request.MaterialName,
            request.Specification,
            request.CategoryCode,
            request.IsInspectionExempt,
            Quantity.Of(request.SafetyStock),
            request.Remark);

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task SetActiveAsync(long id, bool isActive, CancellationToken cancellationToken)
    {
        var material = await FindAsync(id, cancellationToken);

        if (isActive)
        {
            material.Activate();
        }
        else
        {
            material.Deactivate();
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// 查物料，查不到抛业务异常。
    /// 为什么用 DomainException 而不是返回 null 让上层判断？
    /// 因为"改一个不存在的物料"不是正常分支，而是调用方搞错了 Id。
    /// 返回 null 会让每个调用方都写一遍 if，且总有人忘。
    /// </summary>
    private async Task<Material> FindAsync(long id, CancellationToken cancellationToken) =>
        await _db.Materials.FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
        ?? throw new DomainException($"物料 {id} 不存在。");
}
