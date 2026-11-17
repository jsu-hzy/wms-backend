using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inventory;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Inventory.Configurations;

/// <summary>
/// dbo.Label 的映射。
///
/// 两个筛选索引（FEFO 推荐、批次追溯）都只覆盖有效标签：
/// FEFO 永远只查正常状态的标签，把作废/用尽的也放进索引只是白白增大索引体积。
/// </summary>
internal sealed class LabelConfiguration : IEntityTypeConfiguration<Label>
{
    public void Configure(EntityTypeBuilder<Label> builder)
    {
        builder.ToTable("Label");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.LabelCode).HasMaxLength(64).IsRequired();
        builder.Property(x => x.MaterialId).IsRequired();
        builder.Property(x => x.BatchNo).HasMaxLength(50);
        builder.Property(x => x.UnitCode).HasMaxLength(16).IsRequired();
        builder.Property(x => x.ProductionDate).HasColumnType("date");
        builder.Property(x => x.ExpiryDate).HasColumnType("date");
        builder.Property(x => x.SupplierId);
        builder.Property(x => x.SourceType).HasConversion<byte>().IsRequired();
        builder.Property(x => x.SourceNo).HasMaxLength(32);
        builder.Property(x => x.LabelStatus).HasConversion<byte>().IsRequired();

        builder.Property(x => x.InitialQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50);
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.UpdatedBy).HasMaxLength(50);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.LabelCode).IsUnique().HasDatabaseName("UQ_Label_Code");

        builder.HasIndex(x => new { x.MaterialId, x.ExpiryDate })
            .HasDatabaseName("IX_Label_Material_Expiry")
            .IncludeProperties(x => new { x.BatchNo, x.LabelStatus })
            .HasFilter("[LabelStatus] = 1");

        builder.HasIndex(x => new { x.MaterialId, x.BatchNo })
            .HasDatabaseName("IX_Label_Batch")
            .HasFilter("[BatchNo] IS NOT NULL");
    }
}
