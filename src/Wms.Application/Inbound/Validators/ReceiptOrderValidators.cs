using FluentValidation;
using Wms.Contracts.Inbound;

namespace Wms.Application.Inbound.Validators;

/// <summary>
/// 新建收货单校验。
///
/// 这里只校验"请求本身对不对"（必填、长度、取值范围）。
/// "采购必须有供应商""超收不能超过 1.5 倍"这类业务规则在领域层，
/// 因为 Job、批量导入、测试都会走领域层，不会都走 HTTP。
/// </summary>
public sealed class CreateReceiptOrderRequestValidator : AbstractValidator<CreateReceiptOrderRequest>
{
    public CreateReceiptOrderRequestValidator()
    {
        // 单号允许留空：留空时由服务端按 NumberingRule 生成，客户端不再负责取号
        RuleFor(x => x.ReceiptNo)
            .MaximumLength(32).WithMessage("收货单号不能超过 32 个字符。");

        RuleFor(x => x.WarehouseId).GreaterThan(0).WithMessage("必须指定收货仓库。");

        RuleFor(x => x.SourceType)
            .InclusiveBetween((byte)1, (byte)3)
            .WithMessage("来源类型只允许 1(采购) / 2(生产) / 3(退货)。");

        RuleFor(x => x.SourceNo).MaximumLength(32);
        RuleFor(x => x.Remark).MaximumLength(500);

        RuleFor(x => x.Lines)
            .NotEmpty().WithMessage("收货单至少要有一行明细。");

        RuleForEach(x => x.Lines).ChildRules(line =>
        {
            line.RuleFor(x => x.MaterialId).GreaterThan(0).WithMessage("明细行必须指定物料。");
            line.RuleFor(x => x.UnitCode).NotEmpty().WithMessage("明细行必须指定单位。");
            line.RuleFor(x => x.ExpectedQuantity)
                .GreaterThan(0m).WithMessage("应收数量必须大于 0。")
                .Must(v => decimal.Round(v, 4) == v).WithMessage("应收数量最多 4 位小数。");
            line.RuleFor(x => x.Remark).MaximumLength(200);
        });
    }
}

/// <summary>点收校验。</summary>
public sealed class ReceiveLineRequestValidator : AbstractValidator<ReceiveLineRequest>
{
    public ReceiveLineRequestValidator()
    {
        RuleFor(x => x.LineNumber).GreaterThan(0).WithMessage("行号必须大于 0。");

        RuleFor(x => x.ReceivedQuantity)
            .GreaterThanOrEqualTo(0m).WithMessage("实收数量不能为负。")
            .Must(v => decimal.Round(v, 4) == v).WithMessage("实收数量最多 4 位小数。");

        RuleFor(x => x.RejectedQuantity)
            .GreaterThanOrEqualTo(0m).WithMessage("拒收数量不能为负。")
            .Must(v => decimal.Round(v, 4) == v).WithMessage("拒收数量最多 4 位小数。");

        RuleFor(x => x.BatchNo).MaximumLength(50);
    }
}

/// <summary>质检结果校验。</summary>
public sealed class SubmitInspectionRequestValidator : AbstractValidator<SubmitInspectionRequest>
{
    public SubmitInspectionRequestValidator()
    {
        RuleFor(x => x.LineNumber).GreaterThan(0).WithMessage("行号必须大于 0。");

        RuleFor(x => x.QualifiedQuantity)
            .GreaterThanOrEqualTo(0m).WithMessage("合格数量不能为负。")
            .Must(v => decimal.Round(v, 4) == v).WithMessage("合格数量最多 4 位小数。");

        RuleFor(x => x.UnqualifiedQuantity)
            .GreaterThanOrEqualTo(0m).WithMessage("不合格数量不能为负。")
            .Must(v => decimal.Round(v, 4) == v).WithMessage("不合格数量最多 4 位小数。");
    }
}
