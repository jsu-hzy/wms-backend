using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Outbound;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Outbound.Configurations;

/// <summary>dbo.RequisitionOrder 的映射。</summary>
internal sealed class RequisitionOrderConfiguration : IEntityTypeConfiguration<RequisitionOrder>
{
    public void Configure(EntityTypeBuilder<RequisitionOrder> builder)
    {
        builder.ToTable("RequisitionOrder");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.RequisitionNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.WarehouseId).IsRequired();
        builder.Property(x => x.RequesterDept).HasMaxLength(64);
        builder.Property(x => x.RequesterName).HasMaxLength(50);
        builder.Property(x => x.RequiredDate).HasColumnType("date");
        builder.Property(x => x.Priority).HasConversion<byte>().IsRequired();
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.Remark).HasMaxLength(500);

        // 列名与属性名不一致：数据库是 TotalRequestedQty（历史命名），
        // 领域属性叫 TotalRequestedQuantity。显式映射，不要改数据库。
        builder.Property(x => x.TotalRequestedQuantity)
            .HasColumnName("TotalRequestedQty")
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.CreatedBy).HasMaxLength(50);
        builder.Property(x => x.UpdatedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.UpdatedBy).HasMaxLength(50);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.RequisitionNo).IsUnique().HasDatabaseName("UQ_RequisitionOrder_No");

        builder.HasMany(x => x.Lines)
            .WithOne()
            .HasForeignKey(line => line.RequisitionOrderId)
            .HasConstraintName("FK_RequisitionOrderLine_Order")
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary>dbo.RequisitionOrderLine 的映射。</summary>
internal sealed class RequisitionOrderLineConfiguration : IEntityTypeConfiguration<RequisitionOrderLine>
{
    public void Configure(EntityTypeBuilder<RequisitionOrderLine> builder)
    {
        builder.ToTable("RequisitionOrderLine");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.RequisitionOrderId).IsRequired();
        builder.Property(x => x.LineNumber).IsRequired();
        builder.Property(x => x.MaterialId).IsRequired();
        builder.Property(x => x.UnitCode).HasMaxLength(16).IsRequired();
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.RequiredDate).HasColumnType("date");
        builder.Property(x => x.Remark).HasMaxLength(200);

        builder.Property(x => x.RequestedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.AllocatedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.PickedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.ReceivedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.RequisitionOrderId, x.LineNumber })
            .IsUnique()
            .HasDatabaseName("UQ_RequisitionOrderLine_No");
    }
}
