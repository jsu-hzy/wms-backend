using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inbound;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Inbound.Configurations;

/// <summary>
/// dbo.ReceiptOrder 的映射。
///
/// 两个日期字段类型不同，不能混：
/// <c>ExpectedArrivalDate</c> 是 <c>date</c>（只有日期），
/// <c>ActualArrivalAt</c> 是 <c>datetime2(3)</c>（到货时间要精确到毫秒，
/// 否则同一天到货的三车货排不出先后）。
/// </summary>
internal sealed class ReceiptOrderConfiguration : IEntityTypeConfiguration<ReceiptOrder>
{
    public void Configure(EntityTypeBuilder<ReceiptOrder> builder)
    {
        builder.ToTable("ReceiptOrder");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.ReceiptNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.SupplierId);
        builder.Property(x => x.WarehouseId).IsRequired();
        builder.Property(x => x.SourceType).HasConversion<byte>().IsRequired();
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.SourceNo).HasMaxLength(32);
        builder.Property(x => x.ExpectedArrivalDate).HasColumnType("date");
        builder.Property(x => x.ActualArrivalAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.Remark).HasMaxLength(500);

        builder.Property(x => x.TotalExpectedQty)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50);
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.UpdatedBy).HasMaxLength(50);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.ReceiptNo).IsUnique().HasDatabaseName("UQ_ReceiptOrder_No");
        builder.HasIndex(x => new { x.Status, x.ExpectedArrivalDate })
            .HasDatabaseName("IX_ReceiptOrder_Status")
            .IncludeProperties(x => new { x.ReceiptNo, x.SupplierId });

        // 行是聚合的一部分：只允许通过聚合根访问，级联删除也只在这里声明
        builder.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(line => line.ReceiptOrderId)
            .HasConstraintName("FK_ReceiptOrderLine_Order")
            .OnDelete(DeleteBehavior.Cascade);

        // 单据行集合是只读属性 + 私有字段，必须显式告诉 EF 用字段访问
        builder.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
