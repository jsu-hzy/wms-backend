using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inbound;
using Wms.Infrastructure.Persistence.Converters;

namespace Wms.Infrastructure.Persistence.Inbound.Configurations;

/// <summary>
/// dbo.RejectOrder 的映射。
///
/// CreatedBy 是 NOT NULL 且有默认值：实体上给了 "system" 初值，
/// 用例层创建时应传入真实登录名（B3 接 ICurrentUserProvider）。
/// 这里不实现 IAuditable，是因为表里没有 UpdatedAt/UpdatedBy ——
/// 强行继承审计基类会让 EF 去映射不存在的列。
/// </summary>
internal sealed class RejectOrderConfiguration : IEntityTypeConfiguration<RejectOrder>
{
    public void Configure(EntityTypeBuilder<RejectOrder> builder)
    {
        builder.ToTable("RejectOrder");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.RejectNo).HasMaxLength(32).IsRequired();
        builder.Property(x => x.ReceiptOrderId).IsRequired();
        builder.Property(x => x.ReceiptOrderLineId).IsRequired();
        builder.Property(x => x.LabelId);
        builder.Property(x => x.MaterialId).IsRequired();

        builder.Property(x => x.RejectQuantity)
            .HasConversion(QuantityConverter.Instance)
            .HasPrecision(QuantityConverter.Precision, QuantityConverter.Scale)
            .IsRequired();

        builder.Property(x => x.UnitCode).HasMaxLength(16).IsRequired();
        builder.Property(x => x.RejectReason).HasMaxLength(500).IsRequired();
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.HandledAt).HasColumnType("datetime2(3)");

        builder.Property(x => x.CreatedAt)
            .HasColumnType("datetime2(3)")
            .HasDefaultValueSql("SYSDATETIME()")
            .ValueGeneratedOnAdd();

        builder.Property(x => x.CreatedBy).HasMaxLength(50).IsRequired();
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.RejectNo)
            .IsUnique()
            .HasDatabaseName("UQ_RejectOrder_No");
    }
}
