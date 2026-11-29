using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Inventory;

namespace Wms.Infrastructure.Persistence.Inventory.Configurations;

/// <summary>dbo.AuditLog 的映射。</summary>
internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> builder)
    {
        builder.ToTable("AuditLog");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.EntityName).HasMaxLength(100).IsRequired();
        builder.Property(x => x.EntityId).HasMaxLength(64).IsRequired();
        builder.Property(x => x.ActionType).HasConversion<byte>().IsRequired();
        builder.Property(x => x.OldValue);
        builder.Property(x => x.NewValue);
        builder.Property(x => x.OperatorId);
        builder.Property(x => x.OperatorName).HasMaxLength(50);
        builder.Property(x => x.IpAddress).HasMaxLength(64);
        builder.Property(x => x.OccurredAt).HasColumnType("datetime2(3)").IsRequired();
    }
}
