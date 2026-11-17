using FluentValidation;
using Wms.Contracts.MasterData;

namespace Wms.Application.MasterData.Validators;

/// <summary>新建仓库的入参校验。</summary>
public sealed class CreateWarehouseRequestValidator : AbstractValidator<CreateWarehouseRequest>
{
    public CreateWarehouseRequestValidator()
    {
        RuleFor(x => x.WarehouseCode)
            .NotEmpty().WithMessage("仓库编码不能为空。")
            .MaximumLength(16).WithMessage("仓库编码不能超过 16 个字符。");

        RuleFor(x => x.WarehouseName)
            .NotEmpty().WithMessage("仓库名称不能为空。")
            .MaximumLength(64).WithMessage("仓库名称不能超过 64 个字符。");
    }
}

/// <summary>修改仓库的入参校验。</summary>
public sealed class UpdateWarehouseRequestValidator : AbstractValidator<UpdateWarehouseRequest>
{
    public UpdateWarehouseRequestValidator()
    {
        RuleFor(x => x.WarehouseName)
            .NotEmpty().WithMessage("仓库名称不能为空。")
            .MaximumLength(64).WithMessage("仓库名称不能超过 64 个字符。");
    }
}

/// <summary>新建库区的入参校验。</summary>
public sealed class CreateZoneRequestValidator : AbstractValidator<CreateZoneRequest>
{
    public CreateZoneRequestValidator()
    {
        RuleFor(x => x.ZoneCode)
            .NotEmpty().WithMessage("库区编码不能为空。")
            .MaximumLength(16).WithMessage("库区编码不能超过 16 个字符。");

        RuleFor(x => x.ZoneName)
            .NotEmpty().WithMessage("库区名称不能为空。")
            .MaximumLength(64).WithMessage("库区名称不能超过 64 个字符。");

        RuleFor(x => x.WarehouseId).GreaterThan(0).WithMessage("库区必须归属某个仓库。");

        RuleFor(x => x.ZoneType)
            .InclusiveBetween((byte)1, (byte)6)
            .WithMessage("库区类型只允许 1~6（1收货 2存储 3拣货 4发货 5不良品 6在途）。");
    }
}

/// <summary>修改库区的入参校验。</summary>
public sealed class UpdateZoneRequestValidator : AbstractValidator<UpdateZoneRequest>
{
    public UpdateZoneRequestValidator()
    {
        RuleFor(x => x.ZoneName)
            .NotEmpty().WithMessage("库区名称不能为空。")
            .MaximumLength(64).WithMessage("库区名称不能超过 64 个字符。");

        RuleFor(x => x.ZoneType)
            .InclusiveBetween((byte)1, (byte)6)
            .WithMessage("库区类型只允许 1~6（1收货 2存储 3拣货 4发货 5不良品 6在途）。");
    }
}

/// <summary>新建货位的入参校验。</summary>
public sealed class CreateLocationRequestValidator : AbstractValidator<CreateLocationRequest>
{
    public CreateLocationRequestValidator()
    {
        RuleFor(x => x.LocationCode)
            .NotEmpty().WithMessage("货位编码不能为空。")
            .MaximumLength(32).WithMessage("货位编码不能超过 32 个字符。");

        RuleFor(x => x.ZoneId).GreaterThan(0).WithMessage("货位必须归属某个库区。");

        RuleFor(x => x.MaxCapacity)
            .GreaterThanOrEqualTo(0m).WithMessage("容量上限不能为负数。")
            .Must(v => decimal.Round(v, 4) == v).WithMessage("容量上限最多保留 4 位小数。");

        RuleFor(x => x.PickSequence).GreaterThanOrEqualTo(0).WithMessage("拣货顺序不能为负数。");

        RuleFor(x => x.AisleCode).MaximumLength(8);
        RuleFor(x => x.RackNo).MaximumLength(8);
        RuleFor(x => x.PositionNo).MaximumLength(8);
    }
}

/// <summary>修改货位的入参校验。</summary>
public sealed class UpdateLocationRequestValidator : AbstractValidator<UpdateLocationRequest>
{
    public UpdateLocationRequestValidator()
    {
        RuleFor(x => x.MaxCapacity)
            .GreaterThanOrEqualTo(0m).WithMessage("容量上限不能为负数。")
            .Must(v => decimal.Round(v, 4) == v).WithMessage("容量上限最多保留 4 位小数。");

        RuleFor(x => x.PickSequence).GreaterThanOrEqualTo(0).WithMessage("拣货顺序不能为负数。");
    }
}
