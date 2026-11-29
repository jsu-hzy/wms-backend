using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inventory;

namespace Wms.Infrastructure.Persistence.Inventory.Configurations;

/// <summary>
/// dbo.InventorySnapshot 的映射。唯一索引与数据库 UQ_InventorySnapshot_Date_Material 对齐。
/// </summary>
internal sealed class InventorySnapshotConfiguration : IEntityTypeConfiguration<InventorySnapshot>
{
    public void Configure(EntityTypeBuilder<InventorySnapshot> builder)
    {
        builder.ToTable("InventorySnapshot");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.SnapshotDate).HasColumnType("date").IsRequired();
        builder.Property(x => x.MaterialId).IsRequired();
        builder.Property(x => x.WarehouseId).IsRequired();
        builder.Property(x => x.OnHand).HasPrecision(18, 4).IsRequired();
        builder.Property(x => x.Allocated).HasPrecision(18, 4).IsRequired();
        builder.Property(x => x.Frozen).HasPrecision(18, 4).IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").IsRequired();

        builder.HasIndex(x => new { x.SnapshotDate, x.MaterialId, x.WarehouseId })
            .IsUnique()
            .HasDatabaseName("UQ_InventorySnapshot_Date_Material");
    }
}
