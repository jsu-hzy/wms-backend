using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wms.Domain.Common;

namespace Wms.Infrastructure.Persistence.Inbound.Configurations;

/// <summary>
/// dbo.WriteIdempotency 的映射。唯一索引 UQ_WriteIdempotency_Key
/// 是并发重复提交的最后一道防线：插入冲突即代表同一请求已被处理过。
/// </summary>
internal sealed class WriteIdempotencyConfiguration : IEntityTypeConfiguration<WriteIdempotency>
{
    public void Configure(EntityTypeBuilder<WriteIdempotency> builder)
    {
        builder.ToTable("WriteIdempotency");

        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).UseIdentityColumn();

        builder.Property(x => x.Action).HasMaxLength(64).IsRequired();
        builder.Property(x => x.SourceNo).HasMaxLength(64).IsRequired();
        builder.Property(x => x.SourceLineNo);
        builder.Property(x => x.ResultJson).IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnType("datetime2(3)").IsRequired();

        builder.HasIndex(x => new { x.Action, x.SourceNo, x.SourceLineNo })
            .IsUnique()
            .HasDatabaseName("UQ_WriteIdempotency_Key");
    }
}
