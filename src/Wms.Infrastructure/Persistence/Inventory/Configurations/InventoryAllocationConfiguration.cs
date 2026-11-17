using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inventory;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Inventory.Configurations;

/// <summary>
/// dbo.InventoryAllocation 的映射。
///
/// 有 Quantity 与 ConsumedQuantity，都没有 CreatedBy/UpdatedAt 之外的审计列，
/// 所以不套 <c>AuditedEntity</c>（它要求 CreatedBy/UpdatedBy 四件套）。
/// </summary>
internal sealed class InventoryAllocationConfiguration : IEntityTypeConfiguration<InventoryAllocation>
{
    public void Configure(EntityTypeBuilder<InventoryAllocation> builder)
    {
        builder.ToTable("InventoryAllocation");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.BalanceId).IsRequired();
        builder.Property(x => x.LabelId).IsRequired();
        builder.Property(x => x.SourceType).HasConversion<byte>().IsRequired();
        builder.Property(x => x.SourceNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.SourceLineNo);
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.CreatedBy).HasMaxLength(50);
        builder.Property(x => x.ReleasedAt).HasColumnType("datetime2(3)");

        builder.Property(x => x.Quantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.ConsumedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.BalanceId).HasDatabaseName("IX_InventoryAllocation_Balance");
        builder.HasIndex(x => new { x.SourceType, x.SourceNo }).HasDatabaseName("IX_InventoryAllocation_Source");
    }
}
