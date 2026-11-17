using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.MasterData;

namespace Wms.Infrastructure.Persistence.MasterData.Configurations;

/// <summary>
/// dbo.UnitConversion 的映射。
///
/// 唯一约束是 (MaterialId, FromUnitCode, ToUnitCode)：
/// 同一个物料、同一对单位只能有一条换算率。允许两条的话，
/// 换算结果取决于先读到哪一条 —— 这种随机性在库存系统里是灾难。
/// </summary>
internal sealed class UnitConversionConfiguration : IEntityTypeConfiguration<UnitConversion>
{
    public void Configure(EntityTypeBuilder<UnitConversion> builder)
    {
        builder.ToTable("UnitConversion");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.FromUnitCode).HasMaxLength(16).IsRequired();
        builder.Property(x => x.ToUnitCode).HasMaxLength(16).IsRequired();

        // 换算率比库存数量需要更高精度：1/3 这类除不尽的情况很常见
        builder.Property(x => x.Factor).HasPrecision(18, 6).IsRequired();

        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50).HasDefaultValue("system");
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.UpdatedBy).HasMaxLength(50);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.MaterialId, x.FromUnitCode, x.ToUnitCode })
            .IsUnique()
            .HasDatabaseName("UQ_UnitConversion");

        builder.HasOne(x => x.Material)
            .WithMany(m => m.Conversions)
            .HasForeignKey(x => x.MaterialId)
            .HasConstraintName("FK_UnitConversion_Material")
            .OnDelete(DeleteBehavior.Cascade);
    }
}
