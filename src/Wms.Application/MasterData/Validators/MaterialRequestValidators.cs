using FluentValidation;
using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData.Validators;

/// <summary>
/// 新建物料的入参校验。
///
/// 为什么用 FluentValidation 而不是 DataAnnotations？
/// DataAnnotations 表达不了跨字段规则。下面"管效期必须先管批次"这条依赖两个字段，
/// 用 DataAnnotations 只能写成自定义 Attribute，比直接写 When 规则啰嗦得多。
///
/// 注意校验的边界：
/// - 这里管的是"请求本身合不合法"（必填、长度、取值范围）；
/// - 业务规则（效期必须挂批次）虽然也在这里先拦一道，但**领域层还会再拦一次**。
///   这不是重复劳动：领域层那道是给非 HTTP 调用方（Job、批量导入、测试）兜底的。
/// </summary>
public sealed class CreateMaterialRequestValidator : AbstractValidator<CreateMaterialRequest>
{
    public CreateMaterialRequestValidator()
    {
        RuleFor(x => x.MaterialCode)
            .NotEmpty().WithMessage("物料编码不能为空。")
            .MaximumLength(32).WithMessage("物料编码不能超过 32 个字符。");

        RuleFor(x => x.MaterialName)
            .NotEmpty().WithMessage("物料名称不能为空。")
            .MaximumLength(100).WithMessage("物料名称不能超过 100 个字符。");

        RuleFor(x => x.BaseUnitCode)
            .NotEmpty().WithMessage("基本单位不能为空。")
            .MaximumLength(16).WithMessage("基本单位编码不能超过 16 个字符。");

        RuleFor(x => x.SafetyStock)
            .GreaterThanOrEqualTo(0m).WithMessage("安全库存不能为负数。")
            // 与数据库 decimal(18,4) 对齐：小数位超了会被静默截断，宁可提前拦
            .Must(v => decimal.Round(v, 4) == v).WithMessage("安全库存最多保留 4 位小数。");

        RuleFor(x => x.Specification).MaximumLength(200);
        RuleFor(x => x.CategoryCode).MaximumLength(32);
        RuleFor(x => x.Remark).MaximumLength(500);

        RuleFor(x => x.IsBatchManaged)
            .Must((request, isBatchManaged) => !request.IsShelfLifeManaged || isBatchManaged)
            .WithMessage("管效期的物料必须同时开批次管理：效期挂在批次上。")
            .WithName("IsShelfLifeManaged");
    }
}

/// <summary>
/// 修改物料的入参校验。没有编码与批次/效期开关，因为这三个字段不可改。
/// </summary>
public sealed class UpdateMaterialRequestValidator : AbstractValidator<UpdateMaterialRequest>
{
    public UpdateMaterialRequestValidator()
    {
        RuleFor(x => x.MaterialName)
            .NotEmpty().WithMessage("物料名称不能为空。")
            .MaximumLength(100).WithMessage("物料名称不能超过 100 个字符。");

        RuleFor(x => x.SafetyStock)
            .GreaterThanOrEqualTo(0m).WithMessage("安全库存不能为负数。")
            .Must(v => decimal.Round(v, 4) == v).WithMessage("安全库存最多保留 4 位小数。");

        RuleFor(x => x.Specification).MaximumLength(200);
        RuleFor(x => x.CategoryCode).MaximumLength(32);
        RuleFor(x => x.Remark).MaximumLength(500);
    }
}
