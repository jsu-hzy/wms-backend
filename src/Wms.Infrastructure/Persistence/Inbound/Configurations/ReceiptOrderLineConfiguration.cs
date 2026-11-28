using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inbound;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Inbound.Configurations;

/// <summary>
/// dbo.ReceiptOrderLine 的映射。
///
/// 三个数量列统一走 <see cref="QuantityConverter"/>，精度与 <c>Quantity.Scale</c>
/// 和数据库 <c>decimal(18,4)</c> 三者锁死。
/// 批次号/生产日期/有效期是可空的：不管批次的物料收货时这三列都是 NULL。
/// </summary>
internal sealed class ReceiptOrderLineConfiguration : IEntityTypeConfiguration<ReceiptOrderLine>
{
    public void Configure(EntityTypeBuilder<ReceiptOrderLine> builder)
    {
        builder.ToTable("ReceiptOrderLine");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.ReceiptOrderId).IsRequired();
        builder.Property(x => x.LineNumber).IsRequired();
        builder.Property(x => x.MaterialId).IsRequired();
        builder.Property(x => x.UnitCode).HasMaxLength(16).IsRequired();

        builder.Property(x => x.ExpectedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.ReceivedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.RejectedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        // 质检结论的数量拆分。以前只有整行状态（合格/不合格），
        // 部分合格时无法表达"上架 8、退 2"，上架环节只能二选一，必然错一边。
        builder.Property(x => x.QualifiedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.UnqualifiedQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.BatchNo).HasMaxLength(50);
        builder.Property(x => x.ProductionDate).HasColumnType("date");
        builder.Property(x => x.ExpiryDate).HasColumnType("date");
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.Remark).HasMaxLength(200);

        // 这张表只有 CreatedAt 与 RowVersion，没有 CreatedBy ——
        // 不实现 IAuditable，所以必须显式声明 CreatedAt 由数据库生成，
        // 否则 EF 会插入 0001-01-01 覆盖默认值
        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.ReceiptOrderId, x.LineNumber })
            .IsUnique()
            .HasDatabaseName("UQ_ReceiptOrderLine_No");
    }
}
