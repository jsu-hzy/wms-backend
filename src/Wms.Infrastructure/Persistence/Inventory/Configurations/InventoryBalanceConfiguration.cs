using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inventory;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Inventory.Configurations;

/// <summary>
/// dbo.InventoryBalance 的映射。
///
/// <c>UQ_InventoryBalance_Label_Location_Status</c> 是幂等的基础：
/// 同一标签在同一货位同一状态下只能有一条余额。
/// 没有这条唯一约束，并发上架会插出两条各 50 的记录，
/// 库存查询把它们加起来是 100，看起来没错 —— 但部分出库时就只扣了其中一条。
/// </summary>
internal sealed class InventoryBalanceConfiguration : IEntityTypeConfiguration<InventoryBalance>
{
    public void Configure(EntityTypeBuilder<InventoryBalance> builder)
    {
        builder.ToTable("InventoryBalance");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.LabelId).IsRequired();
        builder.Property(x => x.MaterialId).IsRequired();
        builder.Property(x => x.WarehouseId).IsRequired();
        builder.Property(x => x.ZoneId).IsRequired();
        builder.Property(x => x.LocationId).IsRequired();
        builder.Property(x => x.BatchNo).HasMaxLength(50);
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.ExpiryDate).HasColumnType("date");

        // InboundAt 是上架时间，由数据库默认值生成：
        // 这张表没有 CreatedAt/CreatedBy 列，不实现 IAuditable，拦截器不会填它
        builder.Property(x => x.InboundAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.Property(x => x.OnHand)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.Allocated)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.Frozen)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.LabelId, x.LocationId, x.Status })
            .IsUnique()
            .HasDatabaseName("UQ_InventoryBalance_Label_Location_Status");

        builder.HasIndex(x => new { x.MaterialId, x.WarehouseId, x.Status })
            .HasDatabaseName("IX_InventoryBalance_Material")
            .IncludeProperties(x => new { x.OnHand, x.Allocated, x.Frozen, x.LocationId, x.BatchNo, x.ExpiryDate });
    }
}
