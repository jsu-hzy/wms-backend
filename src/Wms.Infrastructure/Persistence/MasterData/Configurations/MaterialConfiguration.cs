using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.MasterData;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.MasterData.Configurations;

/// <summary>
/// dbo.Material 的映射。
///
/// 两处容易出错的地方：
/// 1. <c>SafetyStock</c> 在领域里是 <c>Quantity</c>，必须显式挂值转换器，
///    否则 EF 不知道该怎么把 8 字节结构体写进 decimal 列。
/// 2. 长度限制必须和数据库列一致。EF 的 HasMaxLength 只影响建表与校验，
///    不写就会在插入时才被数据库拒绝 —— 那时候错误信息很难看懂。
/// </summary>
internal sealed class MaterialConfiguration : IEntityTypeConfiguration<Material>
{
    public void Configure(EntityTypeBuilder<Material> builder)
    {
        builder.ToTable("Material");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.MaterialCode).HasMaxLength(32).IsRequired();
        builder.Property(x => x.MaterialName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.Specification).HasMaxLength(200);
        builder.Property(x => x.CategoryCode).HasMaxLength(32);
        builder.Property(x => x.BaseUnitCode).HasMaxLength(16).IsRequired();

        // 布尔列一律不加 HasDefaultValue，原因见 UnitConfiguration 里的说明：
        // 配了默认值后 EF 会把 false 当成"未赋值"，导致"想关掉却存成 true"。
        builder.Property(x => x.IsBatchManaged).IsRequired();
        builder.Property(x => x.IsShelfLifeManaged).IsRequired();
        builder.Property(x => x.IsInspectionExempt).IsRequired();
        builder.Property(x => x.IsActive).IsRequired();
        builder.Property(x => x.Remark).HasMaxLength(500);

        builder.Property(x => x.SafetyStock)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50).HasDefaultValue("system");
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.UpdatedBy).HasMaxLength(50);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.MaterialCode).IsUnique().HasDatabaseName("UQ_Material_Code");
        builder.HasIndex(x => x.MaterialName).HasDatabaseName("IX_Material_Name")
            .IncludeProperties(x => new { x.MaterialCode, x.BaseUnitCode });

        // 单位不可删除（历史物料还要显示），所以外键用 NoAction，由"停用"代替"删除"
        builder.HasOne(x => x.BaseUnit)
            .WithMany()
            .HasForeignKey(x => x.BaseUnitCode)
            .HasConstraintName("FK_Material_Unit")
            .OnDelete(DeleteBehavior.NoAction);
    }
}
