using FluentValidation;
using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData.Validators;

/// <summary>新建员工的入参校验。</summary>
public sealed class CreateEmployeeRequestValidator : AbstractValidator<CreateEmployeeRequest>
{
    public CreateEmployeeRequestValidator()
    {
        RuleFor(x => x.EmployeeNo)
            .NotEmpty().WithMessage("工号不能为空。")
            .MaximumLength(32).WithMessage("工号不能超过 32 个字符。");

        RuleFor(x => x.EmployeeName)
            .NotEmpty().WithMessage("姓名不能为空。")
            .MaximumLength(50).WithMessage("姓名不能超过 50 个字符。");
    }
}

/// <summary>修改员工的入参校验。</summary>
public sealed class UpdateEmployeeRequestValidator : AbstractValidator<UpdateEmployeeRequest>
{
    public UpdateEmployeeRequestValidator()
    {
        RuleFor(x => x.EmployeeName)
            .NotEmpty().WithMessage("姓名不能为空。")
            .MaximumLength(50).WithMessage("姓名不能超过 50 个字符。");
    }
}

/// <summary>
/// 设置库区绑定的入参校验。
/// 空列表是合法的 —— 表示"取消全部库区权限"，
/// 这比"不许为空"更贴近现实（调岗、离职前收权）。
/// </summary>
public sealed class SetEmployeeZonesRequestValidator : AbstractValidator<SetEmployeeZonesRequest>
{
    public SetEmployeeZonesRequestValidator()
    {
        RuleFor(x => x.ZoneIds)
            .NotNull().WithMessage("库区列表不能为 null，取消全部权限请传空数组。");

        RuleForEach(x => x.ZoneIds)
            .GreaterThan(0).WithMessage("库区 Id 必须大于 0。");
    }
}
