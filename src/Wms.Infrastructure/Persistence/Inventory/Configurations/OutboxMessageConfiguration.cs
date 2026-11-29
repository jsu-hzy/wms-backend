using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Common;

namespace Wms.Infrastructure.Persistence.Inventory.Configurations;

/// <summary>dbo.OutboxMessage 的映射。</summary>
internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessage");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.EventType).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Payload).IsRequired();
        builder.Property(x => x.OccurredAt).HasColumnType("datetime2(3)").IsRequired();
        builder.Property(x => x.Status).HasConversion<byte>().IsRequired();
        builder.Property(x => x.RetryCount).IsRequired();
        builder.Property(x => x.ProcessedAt).HasColumnType("datetime2(3)");
        builder.Property(x => x.LastError).HasMaxLength(1000);
    }
}
