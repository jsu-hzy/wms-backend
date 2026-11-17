using FluentValidation;
using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData.Validators;

/// <summary>新建换算规则校验。</summary>
public sealed class CreateUnitConversionRequestValidator : AbstractValidator<CreateUnitConversionRequest>
{
    public CreateUnitConversionRequestValidator()
    {
        RuleFor(x => x.MaterialId).GreaterThan(0).WithMessage("换算规则必须指定物料。");

        RuleFor(x => x.FromUnitCode)
            .NotEmpty().WithMessage("源单位不能为空。")
            .MaximumLength(16).WithMessage("源单位编码不能超过 16 个字符。");

        RuleFor(x => x.ToUnitCode)
            .NotEmpty().WithMessage("目标单位不能为空。")
            .MaximumLength(16).WithMessage("目标单位编码不能超过 16 个字符。");

        RuleFor(x => x.ToUnitCode)
            .Must((request, to) => !string.Equals(request.FromUnitCode?.Trim(), to?.Trim(), StringComparison.OrdinalIgnoreCase))
            .WithMessage("源单位与目标单位不能相同。")
            .When(x => !string.IsNullOrWhiteSpace(x.FromUnitCode) && !string.IsNullOrWhiteSpace(x.ToUnitCode));

        RuleFor(x => x.Factor)
            .GreaterThan(0m).WithMessage("换算率必须大于 0。")
            .Must(v => decimal.Round(v, 6) == v).WithMessage("换算率最多保留 6 位小数。");
    }
}

/// <summary>修改换算率校验。</summary>
public sealed class UpdateUnitConversionRequestValidator : AbstractValidator<UpdateUnitConversionRequest>
{
    public UpdateUnitConversionRequestValidator()
    {
        RuleFor(x => x.Factor)
            .GreaterThan(0m).WithMessage("换算率必须大于 0。")
            .Must(v => decimal.Round(v, 6) == v).WithMessage("换算率最多保留 6 位小数。");
    }
}
