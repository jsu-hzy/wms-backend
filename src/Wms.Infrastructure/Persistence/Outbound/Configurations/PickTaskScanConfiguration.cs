using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Outbound;

namespace Wms.Infrastructure.Persistence.Outbound.Configurations;

/// <summary>
/// dbo.PickTaskScan 的映射。表在 04-outbound.sql 已建，B4 之前一直零接入。
/// ScanResult 显式转 byte，与 CHECK (ScanResult BETWEEN 1 AND 2) 对齐。
/// </summary>
internal sealed class PickTaskScanConfiguration : IEntityTypeConfiguration<PickTaskScan>
{
    public void Configure(EntityTypeBuilder<PickTaskScan> builder)
    {
        builder.ToTable("PickTaskScan");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.PickTaskId).IsRequired();
        builder.Property(x => x.LabelId);
        builder.Property(x => x.LabelCode).HasMaxLength(64);
        builder.Property(x => x.LocationId);
        builder.Property(x => x.ScannedQuantity).HasPrecision(18, 4).IsRequired();
        builder.Property(x => x.ScanResult).HasConversion<byte>().IsRequired();
        builder.Property(x => x.FailReason).HasMaxLength(200);
        builder.Property(x => x.OperatorId);
        builder.Property(x => x.ScannedAt).HasColumnType("datetime2(3)").IsRequired();

        builder.HasOne<PickTask>()
            .WithMany()
            .HasForeignKey(x => x.PickTaskId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
