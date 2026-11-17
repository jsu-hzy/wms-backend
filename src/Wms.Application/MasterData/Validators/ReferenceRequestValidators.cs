using FluentValidation;
using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData.Validators;

/// <summary>
/// 新建单位的入参校验。
///
/// 为什么小数位上界是 4 而不是数据库的 255？
/// 数据库是 tinyint，能存 0~255，但库存数量值对象固定 4 位小数。
/// 允许填 6 位，用户填的数据会在换算时被静默截断，
/// "总差一点"的账在盘点时才炸出来。校验应该卡在业务真实边界，而不是列宽。
/// </summary>
public sealed class CreateUnitRequestValidator : AbstractValidator<CreateUnitRequest>
{
    public CreateUnitRequestValidator()
    {
        RuleFor(x => x.UnitCode)
            .NotEmpty().WithMessage("单位编码不能为空。")
            .MaximumLength(16).WithMessage("单位编码不能超过 16 个字符。");

        RuleFor(x => x.UnitName)
            .NotEmpty().WithMessage("单位名称不能为空。")
            .MaximumLength(32).WithMessage("单位名称不能超过 32 个字符。");

        RuleFor(x => x.DecimalPlaces)
            .LessThanOrEqualTo((byte)4).WithMessage("单位小数位不能超过 4 位（数量值对象只保留 4 位）。");
    }
}

/// <summary>修改单位的入参校验。</summary>
public sealed class UpdateUnitRequestValidator : AbstractValidator<UpdateUnitRequest>
{
    public UpdateUnitRequestValidator()
    {
        RuleFor(x => x.UnitName)
            .NotEmpty().WithMessage("单位名称不能为空。")
            .MaximumLength(32).WithMessage("单位名称不能超过 32 个字符。");

        RuleFor(x => x.DecimalPlaces)
            .LessThanOrEqualTo((byte)4).WithMessage("单位小数位不能超过 4 位（数量值对象只保留 4 位）。");
    }
}

/// <summary>新建往来单位的入参校验。角色 1/2/3 之外一律拒绝。</summary>
public sealed class CreatePartnerRequestValidator : AbstractValidator<CreatePartnerRequest>
{
    public CreatePartnerRequestValidator()
    {
        RuleFor(x => x.PartnerCode)
            .NotEmpty().WithMessage("往来单位编码不能为空。")
            .MaximumLength(32).WithMessage("往来单位编码不能超过 32 个字符。");

        RuleFor(x => x.PartnerName)
            .NotEmpty().WithMessage("往来单位名称不能为空。")
            .MaximumLength(100).WithMessage("往来单位名称不能超过 100 个字符。");

        RuleFor(x => x.PartnerType)
            .InclusiveBetween((byte)1, (byte)3)
            .WithMessage("往来单位类型只允许 1(供应商) / 2(客户) / 3(两者)。");

        RuleFor(x => x.ContactPerson).MaximumLength(50);
        RuleFor(x => x.ContactPhone).MaximumLength(32);
        RuleFor(x => x.Address).MaximumLength(200);
    }
}

/// <summary>修改往来单位的入参校验。</summary>
public sealed class UpdatePartnerRequestValidator : AbstractValidator<UpdatePartnerRequest>
{
    public UpdatePartnerRequestValidator()
    {
        RuleFor(x => x.PartnerName)
            .NotEmpty().WithMessage("往来单位名称不能为空。")
            .MaximumLength(100).WithMessage("往来单位名称不能超过 100 个字符。");

        RuleFor(x => x.PartnerType)
            .InclusiveBetween((byte)1, (byte)3)
            .WithMessage("往来单位类型只允许 1(供应商) / 2(客户) / 3(两者)。");

        RuleFor(x => x.ContactPerson).MaximumLength(50);
        RuleFor(x => x.ContactPhone).MaximumLength(32);
        RuleFor(x => x.Address).MaximumLength(200);
    }
}
